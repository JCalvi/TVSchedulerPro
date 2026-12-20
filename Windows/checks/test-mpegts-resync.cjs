// Test the actual bundled demultiplexer without decoding or running a Windows build.
const fs = require('node:fs')
const path = require('node:path')
const vm = require('node:vm')
const assert = require('node:assert/strict')
const bundlePath = process.argv[2] || path.join(__dirname,'../Blue/javascript/vendor/mpegts.js')
const bundle = fs.readFileSync(bundlePath,'utf8')
const anchor = 't.prototype.parseChunks=function(e,t)'
assert.equal(bundle.split(anchor).length,2)
const context = {console:{log(){},warn(){},error(){},info(){},debug(){}},setTimeout,clearTimeout}
context.self=context;context.window=context;context.navigator={userAgent:'Firefox'}
vm.runInNewContext(bundle.replace(anchor,'globalThis.testDemuxer=t,'+anchor),context)
const Demuxer=context.testDemuxer
const arrayBuffer=bytes=>Uint8Array.from(bytes).buffer

function test(stride) {
  const prefix=stride===192?4:0
  function packet(id) {
    const bytes=Buffer.alloc(stride,0xff)
    bytes.set([0x47,0x40,0,0x10,id],prefix)
    return bytes
  }
  const packets=Array.from({length:12},(_,i)=>packet(i))
  const broken=Buffer.concat([...packets.slice(0,4),Buffer.alloc(17,0xfe),...packets.slice(4,7),
    Buffer.alloc(stride,0xfe),...packets.slice(7)])
  const demux=new Demuxer({ts_packet_size:stride,sync_offset:0},{})
  const received=[]
  demux.onError=demux.onMediaInfo=demux.onTrackMetadata=demux.onDataAvailable=()=>{}
  demux.dispatchAudioVideoMediaSegment=()=>{}
  demux.handleSectionSlice=(buffer,offset,length,misc)=>received.push([new Uint8Array(buffer)[offset],misc.file_position])
  let stash=Buffer.alloc(0),consumed=0
  // Cut through junk, M2TS prefixes and packet bodies as a network loader can.
  for(let cursor=0;cursor<broken.length;){
    const end=Math.min(cursor+137,broken.length)
    stash=Buffer.concat([stash,broken.subarray(cursor,end)])
    const count=demux.parseChunks(arrayBuffer(stash),consumed)
    assert.ok(count>=0&&count<=stash.length)
    stash=stash.subarray(count);consumed+=count;cursor=end
  }
  assert.equal(stash.length,0,'Unexpected retained data')
  assert.deepEqual(received,packets.map((_,i)=>[i,i*stride+(i>=4?17:0)+(i>=7?stride:0)]))
  // A sustained invalid region must be consumed, while a possible split
  // three-packet sync sequence remains available for the next callback.
  const bad=Buffer.alloc(100000,0xfe)
  const used=demux.parseChunks(arrayBuffer(bad),consumed)
  assert.equal(bad.length-used,3*stride-1)
  const next=Buffer.concat([bad.subarray(used),...packets.slice(0,3)])
  const recovered=demux.parseChunks(arrayBuffer(next),consumed+used)
  assert.equal(recovered,next.length)
  assert.deepEqual(received.slice(-3).map(x=>x[0]),[0,1,2])
}
for(const stride of [188,192,204])test(stride)
console.log('TS demuxer packet alignment, corrupt packets, chunk boundaries and bounded recovery passed (188/192/204 bytes)')
// Exercise real H.264/AAC metadata and samples after a corrupt prefix region.
const fixture=fs.readFileSync(process.argv[3]||path.join(__dirname,'fixtures/remote-playback.ts'))
const damaged=Buffer.concat([fixture.subarray(0,4*188),Buffer.alloc(17,0xfe),fixture.subarray(4*188)])
const probe=Demuxer.probe(arrayBuffer(damaged))
assert.ok(probe.match)
const demux=new Demuxer(probe,{})
const tracks=new Set()
let videoSamples=0,audioSamples=0
demux.onError=(type,info)=>{throw Error(type+': '+info)}
demux.onMediaInfo=()=>{}
demux.onTrackMetadata=type=>tracks.add(type)
demux.onDataAvailable=(audio,video)=>{
  audioSamples+=audio.samples.length;videoSamples+=video.samples.length
  audio.samples=[];video.samples=[]
  audio.length=video.length=0
}
let remainder=Buffer.alloc(0),position=0
for(let offset=0;offset<damaged.length;offset+=4093){
  remainder=Buffer.concat([remainder,damaged.subarray(offset,offset+4093)])
  const count=demux.parseChunks(arrayBuffer(remainder),position)
  position+=count;remainder=remainder.subarray(count)
}
assert.equal(remainder.length,0)
assert.deepEqual([...tracks].sort(),['audio','video'])
assert.ok(videoSamples>0&&audioSamples>0,'Corrupt stream produced no media samples')
console.log('H.264/AAC samples recovered from deliberately misaligned recording')
