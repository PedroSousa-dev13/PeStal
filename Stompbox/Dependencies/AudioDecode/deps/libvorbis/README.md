# libvorbis

The decoding library files of libvorbis (https://github.com/xiph/vorbis), copied unchanged from tag **v1.3.7**
(commit 0657aee69dec8508a0011f47f3b69d7538e9d262):

- `lib/`: the libvorbis sources (the `VORBIS_SOURCES` list in libvorbis's `lib/CMakeLists.txt`: `mdct.c`, `smallft.c`,
  `block.c`, `envelope.c`, `window.c`, `lsp.c`, `lpc.c`, `analysis.c`, `synthesis.c`, `psy.c`, `info.c`, `floor1.c`,
  `floor0.c`, `res0.c`, `mapping0.c`, `registry.c`, `codebook.c`, `sharedbook.c`, `lookup.c`, `bitrate.c`), vorbisfile
  (`vorbisfile.c`) and every header in `lib/`.
- `include/vorbis/codec.h`, `include/vorbis/vorbisfile.h` and `COPYING`.

Not copied: the encoder (`vorbisenc.c`, `vorbisenc.h`, and `lib/books/` and `lib/modes/`, which only it uses) and the
tools (`barkmel.c`, `psytune.c`, `tone.c`, `misc.c`).

To update, copy the same files from a newer tag and update this file.

License: BSD-style (Xiph.Org), see COPYING and AudioDecode's THIRD-PARTY-NOTICES.txt.
