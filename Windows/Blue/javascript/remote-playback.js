// Remote playback stays on this page. Never navigate to the raw media URL,
// which browsers may download when they cannot play a transport stream.
(() => {
  'use strict';
  const video = document.getElementById('remoteVideo');
  const status = document.getElementById('playbackStatus');
  if (!video || !status) return;

  let player = null;
  let failed = false;
  let startupTimeout = null;
  const source = new URL(video.dataset.source, location.origin);
  const isTransport = video.dataset.transport === 'true';

  const nav = window.navigator;
  const appleMobile = /iPad|iPhone|iPod/.test(nav?.userAgent || '') ||
    (nav?.platform === 'MacIntel' && nav.maxTouchPoints > 1);
  const assistedMobile = appleMobile && !isTransport && source.searchParams.get('action') === 'stream';
  if (assistedMobile) source.searchParams.set('compatible', '1');

  // The FFmpeg pipe cannot satisfy Safari's byte-range probes. Supply the
  // progressive H.264/AAC fragments through one authenticated sequential GET.
  function streamMobile() {
    const Media = window.MediaSource || window.ManagedMediaSource;
    const mime = 'video/mp4; codecs="avc1.64001f,mp4a.40.2"';
    if (!Media?.isTypeSupported(mime) || !window.ReadableStream) return false;
    const media = new Media();
    const url = URL.createObjectURL(media);
    const controller = new AbortController();
    const {signal} = controller;
    player = {destroy() {
      controller.abort();
      URL.revokeObjectURL(url);
    }};
    if (Media === window.ManagedMediaSource) video.disableRemotePlayback = true;
    media.addEventListener('sourceopen', async () => {
      if (signal.aborted) return;
      try {
        const buffer = media.addSourceBuffer(mime);
        const update = action => new Promise((resolve, reject) => {
          buffer.onupdateend = resolve;
          buffer.onerror = reject;
          buffer.onabort = reject;
          action();
        });
        const response = await fetch(source.href, {credentials:'same-origin', redirect:'error', signal});
        if (!response.ok || !response.body) throw new Error('Stream unavailable');
        const reader = response.body.getReader();
        while (!signal.aborted) {
          const ranges = buffer.buffered;
          if (ranges.length && ranges.end(ranges.length - 1) > video.currentTime + 30) {
            await new Promise(resolve => setTimeout(resolve, 500));
            continue;
          }
          if (ranges.length && ranges.start(0) < video.currentTime - 20)
            await update(() => buffer.remove(0, video.currentTime - 10));
          const {done, value} = await reader.read();
          if (signal.aborted) return;
          if (done) {
            media.endOfStream();
            return;
          }
          await update(() => buffer.appendBuffer(value));
        }
      } catch {
        if (!signal.aborted) fail('Compatibility streaming failed on this device.');
      }
    }, {once:true});
    video.src = url;
    return true;
  }

  function clearStartupTimeout() {
    clearTimeout(startupTimeout);
    startupTimeout = null;
  }

  function stop() {
    clearStartupTimeout();
    if (player) {
      const old = player;
      player = null;
      try { old.destroy(); } catch { /* release browser resources below */ }
    }
    video.pause();
    video.removeAttribute('src');
    video.load();
  }

  function fail(message) {
    if (failed) return;
    failed = true;
    status.textContent = message + ' Use Download recording to open the file in a compatible player.';
    stop();
  }

  // Some browsers accept the declared H.264 profile, then fail on the
  // broadcaster's interlaced frames. Retry once, only during startup.
  function retryVideo() {
    if (failed || source.searchParams.get('action') !== 'stream' ||
        source.searchParams.has('compatible') || video.currentTime > 5) return false;
    clearStartupTimeout();
    source.searchParams.set('compatible', '1');
    init();
    return true;
  }

  function startPlayback() {
    const attempt = source.href;
    // Autoplay can be refused after navigation. Native controls remain usable.
    try {
      Promise.resolve(video.play()).catch(error => {
        if (failed || attempt !== source.href) return;
        if (error.name === 'NotSupportedError' && retryVideo()) return;
        if (error.name === 'NotAllowedError') {
          clearStartupTimeout();
          status.textContent = 'Press Play in the video controls to start.';
        }
        else if (error.name !== 'AbortError') fail('This recording could not be played in your browser.');
      });
    } catch { fail('This recording could not be played in your browser.'); }
  }

  // Network reads may finish well before the last frame. Renew only while
  // playing, including buffered native, MPEG-TS and mobile playback.
  const activity = new URL(source.href);
  activity.searchParams.set('action', 'playing');
  let lastPulse = -Infinity;
  let lastPosition = -1;
  function reportPlaying(start) {
    if (failed || video.paused || video.ended || video.seeking || activity.origin !== location.origin) return;
    const now = performance.now();
    if (!start && (now - lastPulse < 15000 || video.currentTime === lastPosition)) return;
    lastPulse = now;
    lastPosition = video.currentTime;
    fetch(activity.href, {credentials:'same-origin', mode:'same-origin', redirect:'error',
      cache:'no-store', headers:{'X-TVSP-Playback':'1'}}).catch(() => {});
  }
  video.addEventListener('timeupdate', () => reportPlaying(false));
  video.addEventListener('canplay', clearStartupTimeout);
  video.addEventListener('playing', () => {
    clearStartupTimeout();
    if (!failed) status.textContent = '';
    reportPlaying(true);
  });
  video.addEventListener('error', () => {
    if ([3,4].includes(video.error?.code) && retryVideo()) return;
    fail('The recording is unavailable or uses a format your browser cannot decode.');
  });
  // Stop network reads when leaving the player; reinitialise if the browser
  // restores this page from its back/forward cache.
  window.addEventListener('pagehide', () => { failed = true; stop(); });

  function init() {
    failed = false;
    status.textContent = source.searchParams.has('compatible') ?
      'Preparing compatibility playback…' : 'Preparing playback…';
    if (source.origin !== location.origin) {
      fail('Invalid recording source.');
      return;
    }
    if (isTransport) {
      const ts = window.mpegts;
      if (!ts || !ts.isSupported()) {
        fail('Transport stream playback is not supported by this browser.');
        return;
      }
      try {
        player = ts.createPlayer({
          type: 'mpegts', isLive: false, url: source.href, cors: false, withCredentials: true
        }, {
          enableWorker: false, enableWorkerForMSE: false, lazyLoad: true,
          autoCleanupSourceBuffer: true, seekType: 'range'
        });
        const active = player;
        player.on(ts.Events.ERROR, () => {
          // The source may have expired, been deleted or contain unsupported codecs.
          // Defer teardown out of the library's event callback.
          queueMicrotask(() => {
            if (player === active) fail('The recording is unavailable or uses an unsupported transport stream codec.');
          });
        });
        player.attachMediaElement(video);
        player.load();
      } catch {
        fail('Transport stream playback could not be started.');
        return;
      }
    } else if (!assistedMobile || !streamMobile()) {
      // FFmpeg fragmented MP4 and other native containers are handled by the browser's native player.
      video.src = source.href;
    }
    if (!failed) {
      startupTimeout = setTimeout(() => fail('Playback did not start. The recording may be unavailable or unsupported.'), 30000);
      startPlayback();
    }
  }

  window.addEventListener('pageshow', event => { if (event.persisted) init(); });
  init();
})();
