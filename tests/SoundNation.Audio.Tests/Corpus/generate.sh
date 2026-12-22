#!/bin/bash
# Makes the test sounds in this folder. Needs ffmpeg; README.md names the version used.
# Run it from this folder: ./generate.sh <output folder>
set -eu
out="${1:?Usage: generate.sh <output folder>}"
mkdir -p "$out/Supported" "$out/Refused"
cd "$out"

# 0.25 s of silence, then sine tones. The bitexact flags leave out dates and random stream numbers.
make() {
  local name="$1" source="$2"
  shift 2
  ffmpeg -hide_banner -loglevel error -y -f lavfi -i "$source" "$@" \
    -map_metadata -1 -fflags +bitexact -flags:a +bitexact "$name"
}

tone() { printf 'if(gte(t\\,0.25)\\,%s*sin(2*PI*%s*t)\\,0)' "$1" "$2"; }

# Seconds in $1.
mono() { printf "aevalsrc=exprs='%s':s=48000:d=%s:c=mono" "$(tone 0.5 1000)" "$1"; }
stereo() { printf "aevalsrc=exprs='%s|%s':s=48000:d=%s:c=stereo" "$(tone 0.5 1000)" "$(tone 0.5 1500)" "$1"; }
surround() {
  # Front left and right, center, LFE, back left and right.
  printf "aevalsrc=exprs='%s|%s|%s|%s|%s|%s':s=48000:d=%s:c=5.1" \
    "$(tone 0.2 500)" "$(tone 0.2 700)" "$(tone 0.2 900)" "$(tone 0.2 60)" "$(tone 0.2 1100)" "$(tone 0.2 1300)" "$1"
}
back_center() {
  # Front left and right, center, back center.
  printf "aevalsrc=exprs='%s|%s|%s|%s':s=48000:d=%s:c=4.0" \
    "$(tone 0.2 500)" "$(tone 0.2 700)" "$(tone 0.2 900)" "$(tone 0.2 1100)" "$1"
}

make Supported/mp3-cbr-44k.mp3 "$(stereo 1)" -ar 44100 -c:a libmp3lame -b:a 64k
make Supported/mp3-vbr-44k.mp3 "$(stereo 1)" -ar 44100 -c:a libmp3lame -q:a 6
make Supported/mp3-8k-mono.mp3 "$(mono 1)" -ar 8000 -c:a libmp3lame -b:a 16k
make Supported/mp3-cover-art.mp3 "$(stereo 1)" -f lavfi -i color=c=blue:s=16x16:d=0.04 \
  -map 0:a -map 1:v -ar 44100 -c:a libmp3lame -b:a 64k -c:v png -disposition:v attached_pic -id3v2_version 3
make Supported/aac-44k.m4a "$(stereo 1)" -ar 44100 -c:a aac -b:a 64k
make Supported/aac-22k-mono.m4a "$(mono 1)" -ar 22050 -c:a aac -b:a 32k
make Supported/aac-48k-51.m4a "$(surround 1)" -c:a aac -b:a 192k
make Supported/aac-44k.aac "$(stereo 1)" -ar 44100 -c:a aac -b:a 64k -f adts
make Supported/alac-22k-mono.m4a "$(mono 0.5)" -ar 22050 -c:a alac
make Supported/flac-16bit-22k-mono.flac "$(mono 0.5)" -ar 22050 -c:a flac
make Supported/flac-24bit-96k-mono.flac "$(mono 0.5)" -ar 96000 -c:a flac -sample_fmt s32
make Supported/flac-16bit-8k-51.flac "$(surround 0.5)" -ar 8000 -c:a flac -sample_fmt s16
make Supported/aac-48k-40.m4a "$(back_center 1)" -c:a aac -b:a 128k
make Supported/vorbis-44k.ogg "$(stereo 1)" -ar 44100 -c:a libvorbis -q:a 0
make Supported/vorbis-22k-mono.ogg "$(mono 1)" -ar 22050 -c:a libvorbis -q:a 0
make Supported/opus-stereo.opus "$(stereo 1)" -c:a libopus -b:a 48k
make Supported/opus-mono.opus "$(mono 1)" -c:a libopus -b:a 24k
make Supported/opus-51.opus "$(surround 1)" -c:a libopus -b:a 128k -mapping_family 1

make Refused/vorbis-51.ogg "$(surround 1)" -c:a libvorbis -q:a 0

# Only the beginning is needed to recognize these.
make full.oga "$(stereo 0.5)" -ar 44100 -c:a flac -f ogg
make full.aiff "$(mono 0.5)" -ar 8000 -c:a pcm_s16be
head -c 4096 full.oga > Refused/flac-in-ogg.oga
head -c 4096 full.aiff > Refused/aiff.aiff
rm full.oga full.aiff
