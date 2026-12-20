# Live TV and tuner behaviour

Live viewing reads the configurable producer RAM ring (50 MiB by default). The service selects the requested programme and streams it without opening a recording file. Scheduled recordings still wait for the producer’s normal signal validation. The buffer does not support user-controlled timeshifting.

## Channel switching

Install the Windows service and its matching StreamProducer together. After a viewer disconnects, the service keeps a working producer available for up to 12 seconds. Recording and scanning can reclaim it.

Only an idle live producer within the 12-second lease that has completed its first
signal check can retune. The service sends the new frequency and bandwidth over
private stdin. A successful driver call alone is insufficient. Starting at the new
ring head, require a different transport ID, valid PAT and matching PMT, and selected
payload. Pass the probed bytes and parser state to HTTP once. Failure or an 1800 ms
probe timeout triggers a cold start. An active recording prevents retuning. A recording
request on a retuned feed takes priority and starts a fresh validated producer,
which can interrupt viewing. Same-frequency changes still use the warm ring.

Compare 5+ changes within and between networks after initial startup. Record the
new/reused/retuned mode, retune acknowledgement, sync, PAT, PMT, payload and first
HTTP flush from the service log. Times are milliseconds from the HTTP request,
observed in batches. Sync can include residual packets. Compare the producer tune
and Run durations with Kodi Creating InputStream to Creating Demuxer. Check for
wrong-channel flashes, rapid changes, timeout fallback, lease expiry, signal loss
and a test recording before relying on unattended recording. Restore the prior Windows
package as a unit to roll back.

## PID rescan

On Channel List, Re-Scan A/V PIDs starts immediately. The progress indicator counts
configured frequencies and shows time spent on the current one. Stop finishes the
current frequency. Review changed rows and choose Apply selected changes to save.
Closing the dialog leaves the channel list unchanged. Unmatched or incomplete
services are skipped. The scan matches frequency, bandwidth and service ID, so
custom names, guide mappings and capture modes are preserved. Use Auto-Scan
separately to add new services. Updated PIDs apply to future captures and live opens.

## Live PMT selection

Live TV uses the current broadcast programme map for the configured service ID.
If saved PIDs differ, the service logs the broadcast and saved values. Retune
readiness requires a media packet, excluding PCR-only and teletext packets.
Kodi receives the programme's tracks, including alternate audio. If the complete
PAT lacks the saved service ID, legacy matching by configured audio/video PIDs
is still available. When both identifiers disagree, the advertised service ID
takes priority. Check the service ID if a broadcaster has reassigned a channel.

## Recording startup

TS-Mux, DVR-MS and CyberLink recordings check the current tables on the
signal-validated producer before starting the consumer. The probe reads the
existing RAM ring for up to two seconds. It prefers the configured service and
retains valid track choices. A missing service can only be replaced by one
unambiguous match for all configured PIDs after checking the full PAT and PMTs.
The consumer verifies the resolved tracks against the same service. Unverified
starts use the normal recording failure and retry policy. Full TS bypasses this
check. Capture history notes overrides. Recordings keep their initial mapping
until stopped. Codec support still depends on the selected capture mode.

Neither live viewing nor recording changes saved channel data. Re-Scan A/V
PIDs and Apply selected changes update the saved values explicitly.
