# Rawzy

Shows the raw photos on a Windows 10 Mobile phone (made for the Lumia 950), and gets them onto a
computer over Wi-Fi.

- **On the phone**: every raw in the Pictures library in a grid, newest first. No JPEGs. Tap one to
  see it full screen, swipe for the next, pinch or double-tap to zoom. Delete one from there, or
  several with Select in the grid; it asks first.
- **Synced to a folder**: [Rawzy Companion for Windows and Mac](https://github.com/younes-mirzaie/rawzy-companion) copies new
  raws into a folder on the computer, encrypted all the way. Link it by scanning its QR code with the phone;
  Settings lists the linked computers and unlinks them one by one.
- **Cleared after copying**, if you want: off by default. With Clear copied photos on, a raw is deleted from the
  phone 30 days, 2 weeks, 1 week or 24 hours after a linked computer proved that it has an exact copy.

Only the app on the phone deletes photos, and only the raw: a JPEG the camera saved with it
stays. Linked computers can only read. For clearing, the sync app sends the SHA-256 of its copy, read back
from its drive, and the phone compares it with its own photo. The wait starts then; a photo that differs
stays. Turning clearing off forgets every copy, so the wait starts anew.

The phone answers computers (port 8096) while Sync with computers is on and the app is open. With Sync in the
background on, linked computers also get through while the app is closed: Windows keeps the port and
wakes the app for up to half a minute when one connects. It announces itself on the network by Bonjour
(`_rawzy._tcp`), so that linked computers find it again when its address changes.

## Encryption

A linked computer and the phone share a secret key from the QR code, new for each link. Every connection starts
with a [Noise](https://noiseprotocol.org) handshake that needs it (`NNpsk0`, X25519, AES-256-GCM, SHA-256), and
there is no unencrypted way to sync. `core/Secure.cs` has the details; it needs version 0.12 or later of the computer app.

## Raw formats

DNG with ordinary Bayer sensor data is developed on the phone (uncompressed 8 to 16 bit, or lossless
JPEG). NEF, NRW, CR2, ARW, PEF, SRW, ORF, RW2 and RAF show the preview the camera stored in them.
Anything that can't be shown still appears by name and can be copied.

## Where things are

| | |
|---|---|
| `core/` | raw decoder and the server for linked computers, plain C# |
| `core/test/` | runs the core on any computer, compares its pictures with LibRaw's, and syncs Rawzy Companion's own code with it (Windows) |
| `app-uwp/` | the Windows 10 app |
| `art/`, `tools/` | icon sources and the script that renders them |

`build-uwp.ps1` builds and signs the app on Windows.
