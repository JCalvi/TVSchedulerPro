# Stage 4 reliability audit

Use this optional Windows check after substantial changes to scheduling, recovery, capture helpers or power management, or before a milestone release. It has no schedule, push or pull request trigger. It cannot publish an installer. It does not gate normal releases.

## Run on demand

1. Open [Stage 4 reliability audit](https://github.com/JCalvi/TVSchedulerPro/actions/workflows/reliability.yml) in GitHub Actions and select **Run workflow**.
2. Choose a trusted branch, normally **main**, and the soak duration. Use **5 minutes** for a quick check, **30 minutes** after reliability changes or **120 minutes** for a longer pre-release check. Setup and fault tests take additional time. Windows runner minutes apply.
3. Check the run summary for each case. Download the `stage4-<run ID>-<attempt>` artifact for the detailed `stage4-results.jsonl` report. It is retained for 30 days. Save the commit SHA with any hardware results.

The job first runs the existing recorder self-tests, including missing schedules, incomplete EPG data, recurrence collisions and padding, and rejected restores. A failure at this step stops the run before fault injection. The job uses a disposable Windows runner, a separate .NET executable and synthetic data. Only the audit build grants the test assembly access to recorder internals. The test starts its own processes, uses temporary profiles and does not install a service, operate a tuner, send a power command or touch an HTPC. Regular installer and native build tests remain separate.

## What the automated results mean

| Case | Evidence required |
| --- | --- |
| Interrupted recording | Terminate a child with a committed recording and a deliberately incomplete temporary file. Reopen twice, preserve one segment and classify the resumed result as partial. |
| Profile damage | Reject a locked save without changing memory or disk. Recover from the second backup while preserving damaged files. Refuse to silently reset an unrecoverable profile. |
| Storage | Reject new output under a simulated hard free-space limit. Retain expiry information for a renamed folder and a locked file. Preserve a changed replacement and retry eligible cleanup after recovery. |
| Daylight saving | Preserve both Melbourne autumn broadcasts at the same clock time and use the right wake instant across spring and autumn XMLTV offset changes. |
| Catalogue | Index 2,000 synthetic recordings with NFO files, reopen the cache and reuse all metadata. Report elapsed times and require zero recording open checks. |
| Capture helpers | Exercise the recorder's process supervisor with test helpers that exit early, stall before startup, signal a stream error or stop normally. Check cancellation and the progress watchdog. |
| Soak | Check independent reservations, then repeatedly persist and reopen a recording retry, calculate wake time, check playback and recording power holds, and start and stop pairs of simulated helpers. |

The JSON lines include UTC time, revision, case and result. Failures include the exception. Resource samples include completed cycles, handle count, private bytes and managed bytes for the audit parent after collection. Samples are taken after warm-up, roughly every 30 seconds and at the end. Compare the trend across runs of equal duration. The initial failure thresholds are fewer than three cycles per minute on average, more than 64 extra handles or more than 128 MiB of private memory growth at the end. These are investigation thresholds, not proof that a smaller leak is absent.

A failed case leaves the run red even if later cases pass. Check the last start record and runner log if a case has no result. A build failure or hard timeout may leave no report. A cancelled or incomplete run is inconclusive.

## Separate HTPC checks

Use a quiet recording window and disposable recordings. Back up settings first. Record the build number, tuner models, channels, expected and actual times, schedule status and relevant log entries. Restore any temporary settings afterwards.

- [ ] Start two recordings together on different frequencies with two available tuners. Check both files play from the beginning. Repeat on one frequency and check the recordings share a producer.
- [ ] During a test capture, open Live TV and start an EPG scan. Confirm the capture continues and the recording has priority when tuners are scarce.
- [ ] With wake timers enabled, test three sleep and three hibernate cycles, where supported. Check the next wake time before each cycle and verify the recording starts and closes correctly.
- [ ] Play a recording remotely in TVSP. Queue a harmless test task marked **Power management task**. Verify it waits during playback and runs after playback stops, the 90-second grace period expires and other recording or gap restrictions clear.
- [ ] On a disposable test installation with a recording in progress, check that Setup refuses to proceed and leaves the recording undisturbed. Cancel if it offers to continue. The normal installer suite separately checks a recording due during Setup.
- [ ] On an isolated test installation only, stop only the test StreamProducer or StreamConsumer during a disposable recording. Confirm an unrelated tuner keeps recording and that the interruption is reported. Repeat with the other helper.
- [ ] On an isolated test installation only, interrupt the recorder during a disposable capture, restart it and check the segment history and warning. Use a disposable VM for abrupt power loss or real disk exhaustion. Do not cut power to the production HTPC or fill its recording drive.
- [ ] Run an overnight mix of real recordings. Review playback, warnings, event logs and service and helper resource trends. Check that unused helpers exit.

The simulation does not validate physical reception, driver behaviour, actual suspend or resume, sudden power loss, OS-level disk exhaustion or long-term resource usage in the installed native service.
