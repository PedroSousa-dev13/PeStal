# dr_libs

From dr_libs (https://github.com/mackron/dr_libs), copied unchanged, with `LICENSE`:

- `dr_wav.h`, from tag **wav-0.14.6** (commit 35b5c392cc15456736c440a68dbe073178bbffe0)
- `dr_mp3.h`, from tag **mp3-0.7.4** (commit aec2dd20667f54acfdb66031217df6d240f56c52). It's based on minimp3
  (https://github.com/lieff/minimp3, CC0).

AudioDecode compiles their implementations in `AudioDecode/Internal/DrWav.c` and `AudioDecode/Internal/DrMp3.c`, with
`DR_WAV_NO_STDIO`, `DR_MP3_NO_STDIO` and `DR_MP3_FLOAT_OUTPUT`.

To update, copy the same files from a newer `wav-` or `mp3-` tag and update this file.

License: public domain or MIT No Attribution, see LICENSE and AudioDecode's THIRD-PARTY-NOTICES.txt.
