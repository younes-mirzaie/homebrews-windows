# RetroTel

Unofficial Telegram client for Windows 10 Mobile and Windows Phone 8.1. It talks straight to Telegram's servers and isn't made by Telegram.

**Build:** get an `api_id` and `api_hash` from my.telegram.org and put them in `telegram-api.local` here (git-ignored):

```
TG_API_ID=1234567
TG_API_HASH=0123456789abcdef0123456789abcdef
```

- Windows 10: `build-uwp.ps1`, with Visual Studio 2017 or later, its UWP tools and the Windows 10 SDK 10.0.17763
- Windows Phone 8.1: `build-wp81.ps1`, with Visual Studio 2015 and the Windows Phone 8.1 SDK

[How it works](DETAILS.md)

Based on [Amigram](https://github.com/t4llfly/Amigram) by tallfly ([its README](UPSTREAM-README.md)). [MIT](LICENSE).
