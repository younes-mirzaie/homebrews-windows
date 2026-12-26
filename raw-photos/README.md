# Rawzy

Shows the raw photos on a Windows 10 Mobile phone (made for the Lumia 950), and gets them onto a
computer over Wi-Fi.

- **On the phone**: every raw in the Pictures library in a grid, newest first. No JPEGs. Tap one to
  see it full screen, swipe for the next, pinch or double-tap to zoom. Delete one from there, or
  several with Select in the grid; it asks first.
- **In a browser**: turn on Web access in the app and open the address it shows (port 8096) on the
  same Wi-Fi. The browser asks once for the code on the phone, then shows the grid with downloads.
- **Synced to a folder**: [Rawzy for Windows and Mac](https://github.com/younes-mirzaie/rawzy-companion) copies new
  raws into a folder on the computer, encrypted all the way. Link it by scanning its QR code with the phone;
  Web access lists the linked devices and unlinks them one by one.
- **Cleared after copying**, if you want: off by default. With Clear copied photos on, a raw is deleted from the
  phone 30 days, 2 weeks, 1 week or 24 hours after a linked computer proved that it has an exact copy.

Only the app on the phone deletes photos, and only the raw: a JPEG the camera saved with it
stays. Browsers and linked computers can only read. For clearing, the sync app sends the SHA-256 of its copy, read back
from its drive, and the phone compares it with its own photo. The wait starts then; a photo that differs, or
that was only downloaded in a browser, stays. Turning clearing off forgets every copy, so the wait starts anew. The web side answers while the app is open. With Sync in the
background on, linked computers also get through while the app is closed: Windows keeps the port and
wakes the app for up to half a minute when one connects.

## Encryption

A linked computer and the phone share a secret key from the QR code, new for each link. Every connection starts
with a [Noise](https://noiseprotocol.org) handshake that needs it (`NNpsk0`, X25519, AES-256-GCM, SHA-256), and
there is no unencrypted way to sync. `core/Secure.cs` has the details; it needs version 0.12 or later of the computer app.

Browsers can't do this, so downloads there are plain http behind the code: use them on a network you trust.

## Raw formats

DNG with ordinary Bayer sensor data is developed on the phone (uncompressed 8 to 16 bit, or lossless
JPEG). NEF, NRW, CR2, ARW, PEF, SRW, ORF, RW2 and RAF show the preview the camera stored in them.
Anything that can't be shown still appears by name and can be copied.

## Where things are

| | |
|---|---|
| `core/` | raw decoder and web server, plain C#; `core/web/index.html` is the web page |
| `core/test/` | runs the core on any computer and compares its pictures with LibRaw's |
| `app-uwp/` | the Windows 10 app |
| `art/`, `tools/` | icon sources and the script that renders them |

`build-uwp.ps1` builds and signs the app on Windows.
