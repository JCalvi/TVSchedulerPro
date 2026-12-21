// Dependency-free player wiring test; actual decoding is exercised by classic.cjs in Edge.
const assert = require('node:assert/strict')
const fs = require('node:fs')
const vm = require('node:vm')
const path = require('node:path')
const script = fs.readFileSync(path.join(__dirname,'../Blue/javascript/remote-playback.js'),'utf8')

async function scenario({transport=true,supported=true,denied=false,foreign=false,mobile=false,media=true,buffered=false}={}) {
  const listeners = new Map(), windowEvents = new Map()
  const status = {textContent:''}
  const calls = []
  let errorHandler
  const video = {
    currentTime:0,
    dataset:{source:foreign?'https://outside.invalid/media':'/servlet/RemoteRecordings?id=abc&action='+(transport?'play':'stream'),transport:String(transport)},
    addEventListener(name,handler){listeners.set(name,handler)},
    play(){calls.push('play');return denied?Promise.reject({name:'NotAllowedError'}):Promise.resolve()},
    pause(){calls.push('pause')},
    load(){calls.push('reset')},
    removeAttribute(name){delete this[name]}
  }
  const instance = {
    on(name,handler){assert.equal(name,'error');errorHandler=handler},
    attachMediaElement(el){assert.equal(el,video);calls.push('attach')},
    load(){calls.push('load')},
    destroy(){calls.push('destroy')}
  }
  const mpegts = {
    isSupported:()=>supported,
    Events:{ERROR:'error'},
    createPlayer(source,config){
      assert.equal(source.type,'mpegts')
      assert.equal(source.isLive,false)
      assert.equal(source.url,'https://recorder.test/servlet/RemoteRecordings?id=abc&action=play')
      assert.equal(source.cors,false)
      assert.equal(source.withCredentials,true)
      assert.equal(config.enableWorker,false)
      calls.push('create')
      return instance
    }
  }
  class TestURL extends URL {
    static createObjectURL(m){queueMicrotask(()=>m.open());return 'blob:mobile'}
    static revokeObjectURL(){calls.push('revoke')}
  }
  class Media {
    static isTypeSupported(mime){return mime==='video/mp4; codecs="avc1.64001f,mp4a.40.2"'}
    addEventListener(name,fn){if(name==='sourceopen')this.open=fn}
    addSourceBuffer(){
      return {buffered:buffered?{length:1,start:()=>0,end:()=>40}:{length:0},
        remove(start,end){
          calls.push(['remove',start,end])
          this.buffered.length=0
          queueMicrotask(()=>this.onupdateend())
        },appendBuffer(data){
        calls.push('append:'+data.length)
        queueMicrotask(()=>this.onupdateend())
      }}
    }
    endOfStream(){calls.push('end')}
  }
  let now=0
  const pulses=[]
  let timer
  const context={
    performance:{now:()=>now},URL:TestURL,Promise,queueMicrotask,AbortController,
    async fetch(url,opts){
      if(opts.headers?.['X-TVSP-Playback']==='1'){
        pulses.push({url,opts})
        return {ok:true}
      }
      calls.push([url,opts.credentials,opts.redirect])
      opts.signal.addEventListener('abort',()=>calls.push('abort'))
      const chunks=[Buffer.alloc(7),Buffer.alloc(3)]
      return {ok:true,body:{getReader:()=>({read:async()=>({done:!chunks.length,value:chunks.shift()})})}}
    },
    window:{mpegts,navigator:mobile?{platform:"MacIntel",maxTouchPoints:5}:{},ManagedMediaSource:media?Media:null,ReadableStream:true,addEventListener(name,handler){windowEvents.set(name,handler)}},
    location:{origin:'https://recorder.test'},
    document:{getElementById:id=>({remoteVideo:video,playbackStatus:status})[id]},
    setTimeout(fn){timer=fn;return 1},clearTimeout(){timer=null}
  }
  vm.runInNewContext(script,context)
  await Promise.resolve()
  await Promise.resolve()
  return {video,status,calls,pulses,advance:ms=>now+=ms,listeners,windowEvents,error:()=>errorHandler(),timeout:()=>timer?.()}
}

;(async()=>{
  for(const options of [{},{transport:false},{transport:false,mobile:true}]) {
    const viewer=await scenario(options)
    assert.equal(viewer.pulses.length,0)
    viewer.listeners.get('playing')()
    assert.equal(viewer.pulses.length,1)
    const {url,opts}=viewer.pulses[0]
    assert.equal(new URL(url).searchParams.get('action'),'playing')
    assert.equal(new URL(url).searchParams.get('id'),'abc')
    assert.equal(opts.mode,'same-origin')
    assert.equal(opts.cache,'no-store')
    const progress=viewer.listeners.get('timeupdate')
    viewer.video.currentTime=10
    progress()
    assert.equal(viewer.pulses.length,1)
    viewer.advance(15000)
    progress()
    viewer.advance(15000)
    progress() // stalled
    viewer.video.paused=true
    viewer.video.currentTime=30
    progress()
    assert.equal(viewer.pulses.length,2)
    viewer.video.paused=false
    viewer.listeners.get('playing')()
    viewer.video.ended=true
    viewer.advance(15000)
    viewer.video.currentTime=60
    progress()
    viewer.video.ended=false
    viewer.windowEvents.get('pagehide')()
    progress()
    assert.equal(viewer.pulses.length,3)
  }
  const good=await scenario()
  assert.deepEqual(good.calls,['create','attach','load','play'])
  good.listeners.get('playing')()
  assert.equal(good.status.textContent,'')
  good.windowEvents.get('pagehide')()
  assert.deepEqual(good.calls.slice(-3),['destroy','pause','reset'])

  const blocked=await scenario({denied:true})
  blocked.timeout()
  assert.match(blocked.status.textContent,/Press Play/)
  blocked.listeners.get('playing')()
  assert.equal(blocked.status.textContent,'')

  const error=await scenario()
  error.error()
  await Promise.resolve()
  assert.match(error.status.textContent,/Use Download recording/)
  assert.ok(error.calls.includes('destroy'))

  const unsupported=await scenario({supported:false})
  assert.match(unsupported.status.textContent,/Use Download recording/)
  assert.ok(!unsupported.calls.includes('create'))
  const stalled=await scenario()
  stalled.timeout()
  assert.match(stalled.status.textContent,/Playback did not start/)

  const native=await scenario({transport:false})
  assert.equal(native.video.src,'https://recorder.test/servlet/RemoteRecordings?id=abc&action=stream')
  assert.deepEqual(native.calls,['play'])
  native.video.error={code:3}
  native.listeners.get('error')()
  assert.ok(native.video.src.endsWith('&compatible=1'))
  native.listeners.get('error')()
  assert.match(native.status.textContent,/Use Download recording/)
  const late=await scenario({transport:false})
  late.video.currentTime=120
  late.video.error={code:3}
  late.listeners.get('error')()
  assert.match(late.status.textContent,/Use Download recording/)
  const foreign=await scenario({foreign:true})
  assert.match(foreign.status.textContent,/Invalid recording source/)
  assert.ok(!foreign.calls.includes('create'))
  const ipad=await scenario({transport:false,mobile:true,denied:true})
  await new Promise(setImmediate)
  assert.equal(ipad.video.src,'blob:mobile')
  assert.equal(ipad.video.disableRemotePlayback,true)
  assert.match(ipad.status.textContent,/Press Play/)
  assert.deepEqual(ipad.calls,['play',['https://recorder.test/servlet/RemoteRecordings?id=abc&action=stream&compatible=1','same-origin','error'],'append:7','append:3','end'])
  ipad.windowEvents.get('pagehide')()
  assert.deepEqual(ipad.calls.slice(-4),['abort','revoke','pause','reset'])
  const paused=await scenario({transport:false,mobile:true,buffered:true})
  await new Promise(setImmediate)
  assert.equal(paused.calls.length,2)
  paused.video.currentTime=25
  paused.timeout()
  await new Promise(setImmediate)
  assert.deepEqual(paused.calls.slice(2),[['remove',0,15],'append:7','append:3','end'])
  const fallback=await scenario({transport:false,mobile:true,media:false})
  assert.ok(fallback.video.src.endsWith('&compatible=1'))
  const untrusted=await scenario({transport:false,mobile:true,foreign:true})
  assert.match(untrusted.status.textContent,/Invalid recording source/)
  console.log('Remote player wiring, autoplay, cleanup, timeout, codec fallback and URL checks passed')
})().catch(error=>{console.error(error);process.exitCode=1})
