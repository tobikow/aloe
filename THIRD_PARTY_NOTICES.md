# Third-Party Notices

aloè is Copyright (C) 2026 tobikow and distributed under the GPL-3.0, see
[LICENSE](LICENSE). It contains the components below.

The app's folder has the longer license texts in `licenses`. Where to find them
in the source code:

| License | In the app | In the source code |
|---------|------------|--------------------|
| GPL-3.0 | `LICENSE` | `LICENSE` |
| LGPL-2.1 | `licenses/LGPL-2.1.txt` | `external/ffmpeg/licenses/COPYING.LGPLv2.1` |
| Apache-2.0 | `licenses/Apache-2.0.txt` | `AirPlayServerLib/lib/alac/LICENSE` |
| zlib (SDL2) | `licenses/SDL2.txt` | `external/SDL2/LICENSE.txt` |

The complete source code of a release is in its tag of
<https://github.com/tobikow/aloe>, and attached to the release
as an archive.

| Component | Used for | License |
|-----------|----------|---------|
| [AirPlayServer and airplay2-win](#airplayserver-and-airplay2-win) | The receiver aloè grew out of | MIT |
| [PlayFair](#playfair) | Keys of mirroring sessions | GPL-3.0 |
| [ShairPlay and AirplayServer](#shairplay-and-airplayserver) | AirPlay protocol | LGPL-2.1-or-later |
| [libplist](#libplist) | Property lists | LGPL-2.1-or-later |
| [FFmpeg](#ffmpeg-812) | H.264 and AAC decoding | LGPL-2.1-or-later |
| [ALAC](#apple-lossless-audio-codec-alac) | Apple Lossless decoding | Apache-2.0 |
| [mDNSResponder](#mdnsresponder) | Client for Bonjour | BSD-3-Clause, Apache-2.0 |
| [SDL2](#sdl2) | Video and sound output | zlib |
| [axTLS](#axtls) | Cryptography | BSD-3-Clause |
| [curve25519-donna](#curve25519-donna) | Cryptography | BSD-3-Clause |
| [Ed25519](#ed25519) | Cryptography | zlib |
| [http-parser](#http-parser) | HTTP | MIT |

## AirPlayServer and airplay2-win

- Projects: <https://github.com/xenos1337/AirPlayServer>,
  <https://github.com/fingergit/airplay2-win>

```text
MIT License

Copyright (c) 2020 fingergit
Copyright (c) 2025 xenos1337

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## PlayFair

- Files: `AirPlayServerLib/lib/playfair`
- License: GPL-3.0
- Project: <https://github.com/EstebanKubata/playfair>

## ShairPlay and AirplayServer

Most of `AirPlayServerLib/lib` comes from ShairPlay, and the mirroring part from
AirplayServer by dsafa22, which was based on it. Both came here by way of
fingergit/airplay2-win and xenos1337/AirPlayServer, and were changed on the way
and since.

- Copyright: 2011-2018 Juho Vähä-Herttua; 2019 dsafa22
- License: LGPL-2.1-or-later
- Project: <https://github.com/juhovh/shairplay>. AirplayServer is no longer
  online; [RPiPlay](https://github.com/FD-/RPiPlay) documents its author and
  license.

## libplist

- Files: `AirPlayServerLib/lib/plist`
- Copyright: 2009-2016 Nikias Bassen, 2010-2015 Martin Szulecki, 2008 Zach C.
  and others, as named in the files
- License: LGPL-2.1-or-later
- Project: <https://github.com/libimobiledevice/libplist>

## FFmpeg 8.1.2

The app uses a minimal, dynamically linked build with the GPL, nonfree and
version-3 components disabled. It has only `avcodec`, `avutil` and `swscale`
with the AAC and H.264 decoders. You can replace the DLLs with your own build.

- Files: `external/ffmpeg`
- License: LGPL-2.1-or-later, see also `licenses/FFmpeg.md`
- Source: `ffmpeg-8.1.2.tar.xz`, attached to every release, or
  <https://ffmpeg.org/releases/ffmpeg-8.1.2.tar.xz>
- SHA-256 of the source:
  `464beb5e7bf0c311e68b45ae2f04e9cc2af88851abb4082231742a74d97b524c`
- Build script: `scripts/build-ffmpeg-windows.sh`
- Build configuration: `licenses/FFmpeg-build.txt`, in the source code
  `external/ffmpeg/licenses/FFMPEG_BUILD_INFO-*.txt`

The version in `.github/workflows/build.yml` has to change together with the
build, so that a release always comes with the matching source.

## Apple Lossless Audio Codec (ALAC)

The decoder half of Apple's reference implementation, unmodified from
[macosforge/alac](https://github.com/macosforge/alac) at commit `c38887c`.

- Files: `AirPlayServerLib/lib/alac`
- Copyright: Apple Inc.
- License: Apache-2.0

## mDNSResponder

The client part of Apple's Bonjour. The Bonjour service itself is not included.

- Files: `dnssd`. Changes are marked in the files.
- Copyright: Apple Inc.
- License: Apache-2.0, except `dns_sd.h`, `dnssd_clientlib.c`,
  `dnssd_clientstub.c`, `dnssd_ipc.c` and `dnssd_ipc.h`, which are under this
  license:

```text
Copyright (c) 2003-2015 Apple Inc. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1.  Redistributions of source code must retain the above copyright notice,
    this list of conditions and the following disclaimer.
2.  Redistributions in binary form must reproduce the above copyright notice,
    this list of conditions and the following disclaimer in the documentation
    and/or other materials provided with the distribution.
3.  Neither the name of Apple Inc. ("Apple") nor the names of its
    contributors may be used to endorse or promote products derived from this
    software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY APPLE AND ITS CONTRIBUTORS "AS IS" AND ANY
EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL APPLE OR ITS CONTRIBUTORS BE LIABLE FOR ANY
DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## SDL2

- Files: `external/SDL2`
- Copyright: 1997-2025 Sam Lantinga
- License: zlib
- Project: <https://www.libsdl.org>

## axTLS

- Files: `AirPlayServerLib/lib/crypto`

```text
Copyright (c) 2007, Cameron Rich

All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice,
  this list of conditions and the following disclaimer.
* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.
* Neither the name of the axTLS project nor the names of its contributors
  may be used to endorse or promote products derived from this software
  without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR
CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL,
EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO,
PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR
PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF
LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## curve25519-donna

- Files: `AirPlayServerLib/lib/curve25519`

```text
Copyright 2008, Google Inc.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

    * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
    * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
    * Neither the name of Google Inc. nor the names of its
contributors may be used to endorse or promote products derived from
this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Ed25519

- Files: `AirPlayServerLib/lib/ed25519`
- Project: <https://github.com/orlp/ed25519>

```text
Copyright (c) 2015 Orson Peters <orsonpeters@gmail.com>

This software is provided 'as-is', without any express or implied warranty. In
no event will the authors be held liable for any damages arising from the use of
this software.

Permission is granted to anyone to use this software for any purpose, including
commercial applications, and to alter it and redistribute it freely, subject to
the following restrictions:

1. The origin of this software must not be misrepresented; you must not claim
   that you wrote the original software. If you use this software in a product,
   an acknowledgment in the product documentation would be appreciated but is not
   required.
2. Altered source versions must be plainly marked as such, and must not be
   misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.
```

## http-parser

- Files: `AirPlayServerLib/lib/http_parser.c`, `AirPlayServerLib/lib/http_parser.h`

```text
Copyright Joyent, Inc. and other Node contributors.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to
deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or
sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
IN THE SOFTWARE.
```

## NekoDrop

AirDrop uses NekoDrop, which is not part of this app or its packages. On request
the app downloads NekoDrop's own setup from its releases and starts the installed
program as a separate process.

- License: GPL-2.0-only
- Project and source: <https://github.com/zheznanohana/nekodrop>
