# vpxwrap

Telegram's video stickers are VP9 in WebM, with a second VP9 stream that carries transparency.
Windows 10 Mobile can't decode VP9, so RetroTel 10 brings the decoder from
[libvpx](https://github.com/webmproject/libvpx) (BSD 3-clause license plus Google's patent
grant; texts in `bin/ARM`), behind the small C interface in `vpxwrap.c`.

`build-vpx.ps1` builds `bin/ARM/vpxwrap.dll` on a Windows PC with Visual Studio 2022 (ARM32
C++ and UWP tools) and Git for Windows. The app finds the WebM frames itself (`Core10/WebM.cs`)
and calls the DLL for each frame (`Core10/VideoSticker.cs`).
