# RetroTel Emoji

The color emoji font bundled with RetroTel 10 (`app-uwp/RetroTel10/Assets/Fonts/RetroTelEmoji.ttf`), so new emoji show on phones whose system emoji font is older.

- Pictures: [Microsoft Fluent Emoji](https://github.com/microsoft/fluentui-emoji), Flat style (MIT License), and [Twemoji](https://github.com/jdecked/twemoji) v17.0.3 for every flag and for anything Fluent lacks (graphics CC-BY 4.0).
- Flags that Windows 10 Mobile can't join (England, Scotland, Wales, pirate, rainbow, transgender) also get private codes U+F0001 to U+F0006; the app shows those in their place (`Core10/EmojiDisplay.cs`).
- `overrides/` holds our own drawings, used first: the Iran flag with the lion and sun (on Twemoji's stripes, CC-BY 4.0).
- Format: COLR v0 (layered color glyphs), which Windows 10 Mobile draws natively.

Build (Python 3 with `pip install nanoemoji fonttools`):

```
python3 collect.py <fluentui-emoji> <twemoji> svg
nanoemoji --color_format glyf_colr_0 --family "RetroTel Emoji" --output_file RetroTelEmoji.ttf \
  --upem 1024 --ascender 950 --descender -250 --width 1200 svg/*.svg
python3 finish.py build/RetroTelEmoji.ttf RetroTelEmoji.ttf
```

The build takes about half an hour. Sequences keep only their fully-qualified spelling in `collect.py` (COLR v0 allows at most 65535 layer records); `finish.py` adds the spellings without U+FE0F afterwards.

## Emoji picker list

`app-uwp/RetroTel10/Assets/emoji.txt` lists the emoji the picker shows, one category per line in Unicode's order, keeping only those the font draws:

```
python3 emoji-list.py emoji.json ../../app-uwp/RetroTel10/Assets/Fonts/RetroTelEmoji.ttf ../../app-uwp/RetroTel10/Assets/emoji.txt
```

`emoji.json` comes from [iamcal/emoji-data](https://github.com/iamcal/emoji-data) (MIT License).
