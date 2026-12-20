// Dependency-free player wiring test; actual decoding is exercised by classic.cjs in Edge.
const assert = require('node:assert/strict')
const fs = require('node:fs')
const vm = require('node:vm')
const path = require('node:path')
const script = fs.readFileSync(path.join(__dirname,'../Blue/javascript/remote-playback.js'),'utf8')

async function scenario({transport=true,supported=true,denied=false,foreign=false}={}) {
  const listeners = new Map(), windowEvents = new Map()
  const status = {textContent:''}
  const calls = []
  let errorHandler
  const video = {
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
  let timer
  const context={
    URL,Promise,queueMicrotask,
    window:{mpegts,addEventListener(name,handler){windowEvents.set(name,handler)}},
    location:{origin:'https://recorder.test'},
    document:{getElementById:id=>({remoteVideo:video,playbackStatus:status})[id]},
    setTimeout(fn){timer=fn;return 1},clearTimeout(){timer=null}
  }
  vm.runInNewContext(script,context)
  await Promise.resolve()
  await Promise.resolve()
  return {video,status,calls,listeners,windowEvents,error:()=>errorHandler(),timeout:()=>timer?.()}
}

;(async()=>{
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
  console.log('Remote player wiring, autoplay, cleanup, timeout, codec fallback and URL checks passed')
})().catch(error=>{console.error(error);process.exitCode=1})
