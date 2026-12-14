# Third-party components

PadForge redistributes the following components unmodified.

## ViGEmBus 1.22.0 (virtual gamepad kernel driver)

- Source: https://github.com/nefarius/ViGEmBus (release v1.22.0, file `ViGEmBus_1.22.0_x64_x86_arm64.exe`)
- Authenticode signer: Nefarius Software Solutions e.U. (DigiCert)
- SHA-256 of the bundled installer: `89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A`
- Status: the project was archived (retired) by its author in November 2023 and receives no more updates.
- License: BSD 3-Clause

```
BSD 3-Clause License

Copyright (c) 2016-2020, Nefarius Software Solutions e.U.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its
   contributors may be used to endorse or promote products derived from
   this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## HidHide 1.5.230 (optional filter driver that hides controllers)

- Source: https://github.com/nefarius/HidHide (release v1.5.230.0, file `HidHide_1.5.230_x64.exe`)
- Authenticode signer: Nefarius Software Solutions e.U. (DigiCert)
- SHA-256 of the bundled installer: `F4BBBCB82E6258641B887C74BC81C4C5F66E4AA811808DFC304347687B7605F6`
- Shipped next to PadForge but never installed automatically.
- License: MIT

```
MIT License

Copyright (c) 2020 Eric Korff de Gidts
Copyright (c) 2021-2023 Benjamin Höglinger-Stelzer

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## Nefarius.ViGEm.Client 1.21.256 (.NET client library, NuGet)

- Source: https://github.com/ViGEm/ViGEm.NET
- Copyright © Nefarius Software Solutions e.U. 2017-2023
- License: MIT (https://licenses.nuget.org/MIT)

## .NET 8 runtime (bundled by the self-contained publish)

- Copyright © .NET Foundation and Contributors — MIT License (https://github.com/dotnet/runtime)

## HIDMaestro 2.4.2 (extra virtual controllers)

- Source: https://github.com/hifihedgehog/HIDMaestro (release `v2.4.2`, file `HIDMaestro-v2.4.2.zip`)
- Redistributed file: `lib/HIDMaestro.Core.dll` (unmodified)
- SHA-256 of the downloaded archive: `3ad70c8e93a8984eb340faab3cbc72549432971cb8677b9c5eae5faa51a15f36`
- License: MIT (`lib/HIDMaestro-LICENSE.txt`)

## SDL 3.4.22 (controller input)

- Source: https://github.com/libsdl-org/SDL (release `release-3.4.22`, file `SDL3-3.4.22-win32-x64.zip`, official build)
- Redistributed file: `SDL3.dll` (unmodified)
- SHA-256 of the downloaded archive: `274a51d063f1e66dc4a529af80e52e5f9de382be3f045b84f0560d76b277f417` (matches the digest published on the GitHub release)
- License: zlib

```
Copyright (C) 1997-2026 Sam Lantinga <slouken@libsdl.org>

This software is provided 'as-is', without any express or implied
warranty.  In no event will the authors be held liable for any damages
arising from the use of this software.

Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not
   claim that you wrote the original software. If you use this software
   in a product, an acknowledgment in the product documentation would be
   appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
   misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.
```