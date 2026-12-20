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

// Generate independent PSI sections including their transmitted CRC.
function section(table, id, body) {
  const header = [table,0xb0,body.length+9,id>>8,id&255,0xc1,0,0]
  const bytes = Buffer.from([...header,...body])
  let crc = 0xffffffff
  for (const byte of bytes) {
    for (let mask=128;mask;mask>>=1) {
      const feedback = (crc>>>31) ^ Number(Boolean(byte&mask))
      crc = (crc<<1) ^ (feedback ? 0x04c11db7 : 0)
    }
  }
  const trailer=Buffer.alloc(4)
  trailer.writeUInt32BE(crc>>>0)
  return Buffer.concat([bytes,trailer])
}
function packet(pid,cc,start,payload,flags=0) {
  const bytes=Buffer.alloc(188,0xff)
  bytes.set([71,(pid>>8)|(start?64:0),pid&255,0x30|cc,183-payload.length,flags])
  bytes.set(payload,188-payload.length)
  return bytes
}
const pat=section(0,1,[0,7,0xe1,0, 0,42,0xe2,0])
const absent=section(2,7,[0xe1,1,0xf0,0, 27,0xe1,1,0xf0,0])
const present=section(2,42,[0xe2,1,0xf0,0, 27,0xe2,1,0xf0,0,
  6,0xe2,2,0xf0,9, 10,4,101,110,103,0, 0x6a,1,0,
  6,0xe2,3,0xf0,7, 0x56,5,101,110,103,1,1])
const pmtPackets=[packet(512,0,true,[0,...present.subarray(0,17)]),packet(512,1,false,present.subarray(17))]
const tables=[packet(0,0,true,[0,...pat]),packet(256,0,true,[0,...absent])]
const pes=[0,0,1,0xe0,0,0,128,0,0,1]
const junk=Buffer.alloc(193,254)
const filler=packet(8191,0,false,[0])
function examine(parts) {
  const d=new Demuxer({ts_packet_size:188,sync_offset:0},{})
  d.onError=(type,info)=>{throw Error(type+': '+info)}
  d.onMediaInfo=d.onTrackMetadata=d.onDataAvailable=()=>{}
  const stream=Buffer.concat([...parts,filler,filler])
  assert.equal(d.parseChunks(arrayBuffer(stream),0),stream.length)
  return d
}
for (const order of [[...tables,...pmtPackets],[...pmtPackets,...tables],
                     [...pmtPackets,packet(513,14,true,pes),...tables]]) {
  const d=examine([...order,packet(513,15,true,pes),junk,packet(513,0,false,[2,3])])
  assert.equal(d.current_program_,42)
  assert.equal(d.current_pmt_pid_,512)
  assert.equal(d.pmt_.common_pids.ac3,514)
  assert.equal(d.pmt_.pid_stream_type[514],129)
  assert.equal(d.pmt_.pid_stream_type[515],6)
  assert.equal(d.pes_slice_queues_[513].total_length,pes.length+2)
}
const corrupt=Buffer.from(present)
corrupt[corrupt.length-1]^=1
assert.ok(!examine([packet(512,0,true,[0,...corrupt]),packet(513,0,true,pes)]).pmt_)
for (const bad of [packet(513,2,false,[2]),packet(513,1,false,[2],128)]) {
  const d=examine([...tables,...pmtPackets,packet(513,0,true,pes),
    packet(514,1,true,[0,0,1,189,0,80,128,0,0]),junk,bad,packet(514,2,false,[1])])
  assert.ok(!d.pes_slice_queues_[513])
  assert.equal(d.pes_slice_queues_[514].total_length,10)
}
console.log('Filtered services, split/early PMT, CRC, DVB AC-3, teletext and per-PID continuity passed')

// Layer II at 48 kHz / 256 kbps. Each PES begins partway through a frame.
{
  const d=new Demuxer({ts_packet_size:188,sync_offset:0},{})
  const frame=Buffer.alloc(768,17)
  frame.set([255,252,196,0])
  const stream=Buffer.concat([Buffer.alloc(52),frame,frame,frame.subarray(0,70)])
  const rates=[]
  d.onTrackMetadata=(_,meta)=>rates.push(meta.audioSampleRate)
  d.onMediaInfo=d.onDataAvailable=()=>{}
  d.parseMP3Payload(stream.subarray(0,702),0)
  d.parseMP3Payload(stream.subarray(702,1588),2160)
  d.parseMP3Payload(stream.subarray(1588),4320)
  assert.deepEqual(rates,[48000])
  assert.equal(d.audio_track_.samples.length,2)
  for(const sample of d.audio_track_.samples) assert.deepEqual(Buffer.from(sample.unit),frame)
  assert.equal(d.audio_track_.samples[1].pts-d.audio_track_.samples[0].pts,24)
  console.log('Split MPEG Layer II frames and timestamps passed')
}

// Optional local recording, supplied separately to keep private broadcasts out of Git.
if (process.argv[4]) {
  const recording=fs.readFileSync(process.argv[4])
  for (const size of [4093,262144]) {
    const d=new Demuxer(Demuxer.probe(arrayBuffer(recording)),{})
    const codecs=new Set()
    let audioCount=0,videoCount=0,pos=0
    d.onError=demux.onError
    d.onMediaInfo=()=>{}
    let audioInits=0
    d.onTrackMetadata=(kind,meta)=>{
      codecs.add(meta.codec)
      if(kind==='audio') audioInits++
    }
    d.onDataAvailable=(audio,video)=>{
      if(audio){audioCount+=audio.samples.length;audio.samples=[];audio.length=0}
      if(video){videoCount+=video.samples.length;video.samples=[];video.length=0}
    }
    for(let end=size;end<recording.length+size;end+=size)
      pos+=d.parseChunks(arrayBuffer(recording.subarray(pos,end)),pos)
    if(codecs.has('mp3')) assert.equal(audioInits,1)
    assert.ok((codecs.has('mp3') || codecs.has('ac-3')) && [...codecs].some(c=>c.startsWith('avc1')))
    assert.ok(audioCount && videoCount)
    console.log({size,service:d.current_program_,audioCount,videoCount})
  }
}
