// Reproduce TVSP's small packet recovery patch without rebuilding upstream.
const fs = require('node:fs')
const crypto = require('node:crypto')
const assert = require('node:assert/strict')
const upstreamHash = 'bda31748736a69cb610c2edf4623e633f1f4f47b5bda83668c8d287e51b0c3a8'
// Inject readable methods into the pinned TS demuxer. Keep these self-contained.
function installRecovery(proto) {
  // Reuse the upstream section assembler for PMTs split across packets.
  // A filtered capture can contain one PMT before the multiplex-wide PAT.
  proto.tvspSection = function(pid, bytes, offset, start) {
    if (pid === 0 || pid === this.current_pmt_pid_) return true
    if (this.pmt_ || pid < 16 || pid === 8191) return false
    if (!start) return !!this.section_slice_queues_[pid]?.total_length
    const table = offset + 1 + bytes[offset]
    return bytes[table] === 2 && (bytes[table + 1] & 0xf0) === 0xb0
  }

  proto.tvspMap = function(pid, data) {
    const end = data.length - 4
    if (end < 12 || data.length > 1024 || data[0] !== 2 || !(data[5] & 1) || data[6] !== 0) return
    const service = (data[3] << 8) | data[4]
    if (!service || (this.pmt_ && service !== this.current_program_)) return
    // Validate MPEG-2 section CRC before trusting an otherwise unknown PID.
    let crc = -1
    for (const byte of data) {
      crc ^= byte << 24
      for (let bit = 0; bit < 8; bit++)
        crc = (crc << 1) ^ (crc < 0 ? 0x04c11db7 : 0)
    }
    if (crc !== 0) return
    const media = []
    let pos = 12 + (((data[10] & 15) << 8) | data[11])
    while (pos < end) {
      if (pos + 5 > end) return
      const next = pos + 5 + (((data[pos + 3] & 15) << 8) | data[pos + 4])
      if (next > end) return
      // Normalise DVB private AC-3 for upstream's existing AC-3 parser.
      // Leave other private streams (including teletext) untouched.
      for (let tag = pos + 5; tag < next;) {
        const size = data[tag + 1]
        if (tag + 2 > next || tag + 2 + size > next) return
        if (data[pos] === 6 && data[tag] === 0x6a && size >= 1) data[pos] = 0x81
        if (data[pos] === 6 && data[tag] === 5 && size >= 4 &&
            ['AV01','Opus'].includes(String.fromCharCode(...data.subarray(tag + 2, tag + 6))))
          media.push(((data[pos + 1] & 31) << 8) | data[pos + 2])
        tag += 2 + size
      }
      if ([3,4,15,17,27,36,129,135].includes(data[pos]))
        media.push(((data[pos + 1] & 31) << 8) | data[pos + 2])
      pos = next
    }
    if (pos !== end) return
    if (this.pmt_) return this.parsePMT(data)
    const maps = this.tvspMaps_ || (this.tvspMaps_ = new Map())
    if (maps.size >= 64 && !maps.has(pid)) maps.delete(maps.keys().next().value)
    maps.set(pid, {service, media, data})
  }

  proto.tvspSelect = function(pid, bytes, offset) {
    if (!this.tvspMaps_ || bytes[offset] || bytes[offset+1] || bytes[offset+2] !== 1) return
    for (const [mapPid, map] of this.tvspMaps_) {
      if (!map.media.includes(pid)) continue
      if (this.pat_ && this.pat_.program_pmt_pid[map.service] !== mapPid) continue
      this.current_program_ = map.service
      this.current_pmt_pid_ = mapPid
      this.parsePMT(map.data)
      this.tvspMaps_.clear()
      return
    }
  }

  // Only payload packets increment the counter. A byte slip between intact
  // packets need not invalidate a PES spanning that slip.
  proto.tvspAccept = function(pid, bytes, control, counter) {
    const counters = this.tvspCounters_ || (this.tvspCounters_ = new Map())
    const invalid = (bytes[1] & 128) || !control || ((control & 2) && bytes[4] > 183)
    const discontinuity = (control & 2) && bytes[4] && (bytes[5] & 128)
    const payload = (control & 1) && (control === 1 || bytes[4] < 183)
    const last = counters.get(pid)
    // A repeated payload counter can be a retransmission. Ignore it without
    // appending the same bytes twice or discarding a valid partial PES.
    if (!invalid && !discontinuity && payload && last === counter && this.pes_slice_queues_[pid]) return false
    if (invalid || discontinuity || (payload && last !== undefined && counter !== ((last+1)&15))) {
      delete this.pes_slice_queues_[pid]
      delete this.section_slice_queues_[pid]
      if (this.pmt_ && pid === this.pmt_.common_pids.adts_aac) this.aac_last_incomplete_data_ = null
      counters.delete(pid)
    }
    if (invalid) return false
    if (payload) counters.set(pid, counter)
    return true
  }
}

function patch(input) {
  assert.equal(crypto.createHash('sha256').update(input).digest('hex'),upstreamHash,'Wrong upstream mpegts.js distribution')
  const original = input.toString('utf8')
  const before = 'var i=0;for(this.first_parse_&&(this.first_parse_=!1,i=this.sync_offset_);i+this.ts_packet_size_<=e.byteLength;){var a=t+i;192===this.ts_packet_size_&&(i+=4);var n=new Uint8Array(e,i,188),o=n[0];if(71!==o){r.default.e(this.TAG,"sync_byte = ".concat(o,", not 0x47"));break}'
  // i is the physical packet start, including the M2TS prefix or RS parity.
  // Never consume the last two packets plus a partial third until the next
  // chunk can confirm alignment. Continue scanning on subsequent callbacks.
  const after = `var i=0,tvspBytes=new Uint8Array(e),tvspStride=this.ts_packet_size_,tvspPrefix=192===tvspStride?4:0;
  for(this.first_parse_&&(this.first_parse_=!1,i=this.sync_offset_);i+tvspStride<=e.byteLength;){
    if(this.tvspResync_||71!==tvspBytes[i+tvspPrefix]){
      if(!this.tvspResync_){
        this.tvspResync_=true;
        r.default.w(this.TAG,"TS sync lost; searching for packet alignment");
      }
      var tvspFound=-1;
      for(var tvspCandidate=i;tvspCandidate+3*tvspStride<=tvspBytes.length;tvspCandidate++){
        var tvspAt=tvspCandidate+tvspPrefix;
        if(71===tvspBytes[tvspAt]&&71===tvspBytes[tvspAt+tvspStride]&&71===tvspBytes[tvspAt+2*tvspStride]&&
           (48&tvspBytes[tvspAt+3])&&(48&tvspBytes[tvspAt+tvspStride+3])&&(48&tvspBytes[tvspAt+2*tvspStride+3])){
          tvspFound=tvspCandidate;break;
        }
      }
      if(tvspFound<0){i=Math.max(i,tvspBytes.length-(3*tvspStride-1));break}
      i=tvspFound;this.tvspResync_=false;
    }
    var a=t+i;192===this.ts_packet_size_&&(i+=4);var n=new Uint8Array(e,i,188),o=n[0];`
  let result = original
  function change(from, to) {
    assert.equal(result.split(from).length,2,'Unexpected upstream anchor: '+from)
    result = result.replace(from,()=>to)
  }
  const anchor = 't.prototype.parseChunks=function(e,t)'
  change(anchor, '('+installRecovery.toString().replace(/\r\n/g,'\n')+')(t.prototype),'+anchor)
  change('h={},f=4;if(2==_||3==_)',
    'h={},f=4;if(!this.tvspAccept(d,n,_,l)){i=a-t+tvspStride;continue}if(2==_||3==_)')
  change('if(1==_||3==_)if(0===d||d===this.current_pmt_pid_||',
    'if(!this.pmt_&&s)this.tvspSelect(d,n,f);if(1==_||3==_)if(this.tvspSection(d,n,f,s)||')
  change('i===this.current_pmt_pid_?this.parsePMT(t):',
    '(!this.pmt_||i===this.current_pmt_pid_)?this.tvspMap(i,t):')
  change('this.pat_=s,this.current_program_=_,this.current_pmt_pid_=l','this.pat_=s')
  change(before,after)
  return '/*! TVSP modification: TS recovery, service selection and DVB AC-3. See Windows/checks/patch-mpegts.cjs. */\n'+
    result.replace(/\n\/\/# sourceMappingURL=mpegts\.js\.map\s*$/,'\n')
}
if(require.main===module){
  const [, , input, output]=process.argv
  assert.ok(input&&output,'Usage: node patch-mpegts.cjs upstream/dist/mpegts.js output.js')
  fs.writeFileSync(output,patch(fs.readFileSync(input)))
}
module.exports=patch
