# Synthetic remote playback fixture

`remote-playback.ts` is a five-second generated H.264/AAC transport stream (160×90 test bars and a sine wave). It contains no broadcast or third-party media and is used only for automated testing. It is not shipped with the installer.

Reproduce with FFmpeg:

```sh
ffmpeg -f lavfi -i 'testsrc2=size=160x90:rate=15' -f lavfi -i 'sine=frequency=440:sample_rate=48000' -t 5 -c:v libx264 -profile:v baseline -pix_fmt yuv420p -crf 30 -g 15 -c:a aac -b:a 48k -f mpegts remote-playback.ts
```
