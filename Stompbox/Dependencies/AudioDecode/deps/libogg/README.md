# libogg

The library files of libogg (https://github.com/xiph/ogg), copied unchanged from tag **v1.3.6**
(commit be05b13e98b048f0b5a0f5fa8ce514d56db5f822): `src/bitwise.c`, `src/framing.c`, `src/crctable.h`,
`include/ogg/ogg.h`, `include/ogg/os_types.h` and `COPYING`. The `include/ogg` folder is kept, because libvorbis includes
`<ogg/ogg.h>`.

`include/ogg/config_types.h` is not libogg's: it's written by hand in place of the one libogg's build generates from
`config_types.h.in` (fixed-size types from `<stdint.h>`).

To update, copy the same files from a newer tag, check `config_types.h.in` for changes, and update this file.

License: BSD-style (Xiph.Org), see COPYING and AudioDecode's THIRD-PARTY-NOTICES.txt.
