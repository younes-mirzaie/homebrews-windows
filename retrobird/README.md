# Retrobird

Mail for Windows Phone 8.1 and [Windows 10 Mobile](app-uwp). Works with IMAP and SMTP accounts and Outlook.com, with modern TLS, offline mail and new mail notifications. It talks only to your mail servers.

**Build:** `.\build.ps1` (`-NoDeploy` to skip installing), with Visual Studio 2015, the Windows Phone 8.1 SDK and the retrofox ARM toolchain and NSS build.

**Test on Linux:** `cd helper && make && test/run-tests.sh`

[How it works](DETAILS.md) · [Protocol](PROTOCOL.md)

Uses Mozilla's NSS and NSPR (MPL-2.0).
