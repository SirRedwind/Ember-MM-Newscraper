# Corresponding source and FFmpeg build configuration

These archives accompany the Ember release binaries. Retain this directory with the matching public application source and make the source archives available alongside the binary release.

| Archive | Provenance | SHA-256 |
| --- | --- | --- |
| `FFmpeg-8.1.4-ffe6cbcbb34c.tar.gz` | [FFmpeg commit ffe6cbcbb34c2e352d18ca16b998e4887354a418](https://github.com/FFmpeg/FFmpeg/commit/ffe6cbcbb34c2e352d18ca16b998e4887354a418) | `e7e48a9eca97a6d4fc084e81a2e924716eae6d7f40117383bc11c3d0ca62d99b` |
| `MinGW-w64-38da246f8.tar.gz` | [MinGW-w64 commit 38da246f8b5ba7bf4a8c7f01fca63febd2de53a1](https://github.com/mingw-w64/mingw-w64/commit/38da246f8b5ba7bf4a8c7f01fca63febd2de53a1) for the linked compiler runtime and headers | `139f351a0a9d4306f5f02184191e4e45b1ad3ce13f0c41ec4fbc97c9a8e042b5` |
| `TheTVDBApi-1.2.0-f6635567.zip` | [TheTVDBApi author's NugetPackage1.2.0.0 source release](https://github.com/VDSoft/TheTVDBApi/tree/f66355676f56a4c23cb69a9de61dcbe2b36f2b27) | `3f3e9c3b83364894a2299e46bdffd08c38bb56b559500ef90091763d22ace20b` |

## FFmpeg

The source snapshot identifies itself as FFmpeg 8.1.4. The Ember executables are GCC/MinGW Windows builds with FFmpeg's GPL version 3 or later configuration. `cropdetect` requires the GPL configuration. No optional external multimedia libraries were enabled. The application distributes `ffmpeg.exe`; `ffprobe.exe` was built for isolated verification only.

| Ember binary | SHA-256 |
| --- | --- |
| `EmberAPI/x86/ffmpeg.exe` | `742e310b36fe2c259283fce2c6744344a2529c80b14b9f4325377846d3a88a0e` |
| `EmberAPI/x64/ffmpeg.exe` | `bbc85fd78048ed436b3d64b77f00715778d90af178d8fe60f7ccdf59be187c11` |

### Build tools

The build used an isolated [MSYS2 base archive dated 2026-11-20](https://github.com/msys2/msys2-installer/releases/tag/2026-11-20) with its published SHA-256 `bd267f65e3656706d5e3b27d4f7d6c498e8ee3a54fcc3be200b7079bfc01f74a`, updated through MSYS2's signed packages. The actual tool versions were:

- MSYS2 MinGW GCC and libgcc 16.2.0-7 ([source package](https://mirror.msys2.org/mingw/sources/mingw-w64-gcc-16.2.0-7.src.tar.zst)). The GCC runtime exception is included with the executable notices.
- MinGW-w64 CRT, headers and winpthreads 14.0.0.r777.g38da246f8-2. The corresponding upstream source is provided above. `msys2-runtime-recipes/` contains the exact MSYS2 package recipes for those components.
- Binutils 2.47-5, NASM 3.02-1 and GNU Make 4.4.1-3.

Use a separate clean extraction of the specified FFmpeg source for each architecture. In the MSYS2 shell with the appropriate compiler installed, build the x86 executables using:

```sh
export PATH=/mingw32/bin:/usr/bin
./configure --arch=x86 --target-os=mingw32 --cc=gcc \
  --enable-gpl --enable-version3 --disable-autodetect --disable-doc \
  --disable-debug --disable-ffplay --disable-shared --enable-static \
  --extra-ldflags=-static
make -j10 ffmpeg.exe ffprobe.exe
```

For the x64 helper, use a separate clean extraction and:

```sh
export PATH=/mingw64/bin:/usr/bin
./configure --arch=x86_64 --target-os=mingw32 --cc=gcc \
  --enable-gpl --enable-version3 --disable-autodetect --disable-doc \
  --disable-debug --disable-ffplay --disable-shared --enable-static \
  --extra-ldflags=-static
make -j10 ffmpeg.exe
```

The complete FFmpeg source, license texts, configure script and makefiles are in the corresponding archive. The build used the unmodified source. The original license and runtime notices are in [EmberAPI/FFmpeg-Licenses](../../EmberAPI/FFmpeg-Licenses) and are copied to the application `Bin/FFmpeg-Licenses` directory.
