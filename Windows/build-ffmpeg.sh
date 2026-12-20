#!/usr/bin/env bash
# Run from Windows/ on Linux with MinGW-w64. Native mode is for local media tests.
set -euo pipefail
version=7.1.6
archive=ffmpeg-$version.tar.xz
out="$PWD/ffmpeg-package"
mkdir -p "$out"
if [[ ! -f "$archive" ]]; then
    curl --fail --location --retry 3 "https://ffmpeg.org/releases/$archive" -o "$archive"
fi
echo "d1406dea139dba8b99409d78222272fe25fe30cc5dad7e11c70874f45e4ed17f  $archive" | sha256sum --check
x264=x264_0.164.3108+git31e19f9.orig.tar.gz
if [[ ! -f x264.tar.gz ]]; then
    curl --fail --location --retry 3 "https://deb.debian.org/debian/pool/main/x/x264/$x264" -o x264.tar.gz
fi
echo "41606cb8e788a7f8c4514290646d4ba5c7bc68d9e1ccd1a73f446a90546913eb  x264.tar.gz" | sha256sum --check
prefix="$PWD/media-libs"
mkdir -p "$prefix"
tar -xf x264.tar.gz
cp x264.tar.gz "$out/"
(
    cd x264-0.164.3108+git31e19f9
    cp COPYING "$out/x264-COPYING"
    cross=(--host=x86_64-w64-mingw32 --cross-prefix=x86_64-w64-mingw32-)
    if [[ ${1:-} == native ]]; then cross=(); fi
    ./configure "${cross[@]}" --prefix="$prefix" --enable-static --disable-cli --disable-opencl --bit-depth=8
    make -j"$(nproc)" install
)
export PKG_CONFIG_LIBDIR="$prefix/lib/pkgconfig"
tar -xf "$archive"
cp "$archive" build-ffmpeg.sh "$out/"
cd "ffmpeg-$version"
cp COPYING.GPLv2 COPYING.LGPLv2.1 "$out/"
target=(--enable-cross-compile --target-os=mingw32 --arch=x86_64 --cross-prefix=x86_64-w64-mingw32- --extra-ldflags=-static)
if [[ ${1:-} == native ]]; then target=(); fi
./configure "${target[@]}" --disable-autodetect --disable-network --disable-doc --disable-debug \
    --enable-gpl --enable-libx264 --pkg-config=pkg-config --pkg-config-flags=--static --disable-everything --disable-ffplay --disable-ffprobe --disable-devices \
    --enable-protocol=pipe --enable-demuxer=mpegts --enable-muxer=mp4 \
    --enable-parser=h264,mpegvideo,aac,aac_latm,mpegaudio,ac3 --enable-decoder=h264,mpeg2video,mp2,mp3,ac3,eac3,aac,aac_latm \
    --enable-encoder=aac,libx264 --enable-filter=yadif,scale,aresample,aformat,anull --enable-bsf=aac_adtstoasc,extract_extradata
make -j"$(nproc)"
if [[ ${1:-} == native ]]; then cp ffmpeg "$out/"; else cp ffmpeg.exe "$out/"; fi
