// Reproduce TVSP's small packet recovery patch without rebuilding upstream.
const fs = require('node:fs')
const crypto = require('node:crypto')
const assert = require('node:assert/strict')
const upstreamHash = 'bda31748736a69cb610c2edf4623e633f1f4f47b5bda83668c8d287e51b0c3a8'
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
        this.pes_slice_queues_={};this.section_slice_queues_={};
        this.aac_last_incomplete_data_=null;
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
  assert.equal(original.split(before).length,2,'Expected exactly one TS demux loop')
  return '/*! TVSP modification: recover packet alignment after TS sync loss. See Windows/checks/patch-mpegts.cjs. */\n'+
    original.replace(before,after).replace(/\n\/\/# sourceMappingURL=mpegts\.js\.map\s*$/,'\n')
}
if(require.main===module){
  const [, , input, output]=process.argv
  assert.ok(input&&output,'Usage: node patch-mpegts.cjs upstream/dist/mpegts.js output.js')
  fs.writeFileSync(output,patch(fs.readFileSync(input)))
}
module.exports=patch
