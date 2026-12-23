# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
#
# Makes DNG files with a known scene in the forms cameras write, develops them with the shared core
# and compares against LibRaw. Needs: numpy rawpy pillow, and the .NET SDK.
#   python make_dngs.py <empty folder>
import io, os, struct, subprocess, sys
import numpy as np, rawpy
from PIL import Image

W, H = 1200, 900
NEUTRAL = (0.5, 1.0, 0.625)
CM = [0.9, -0.3, -0.1, -0.4, 1.3, 0.1, -0.05, 0.2, 0.6]


def scene():
    y, x = np.mgrid[0:H, 0:W]
    s = np.zeros((H, W, 3))
    cols = [(.8, .1, .1), (.1, .7, .1), (.1, .1, .8), (.7, .7, .1), (.6, .6, .6), (.05, .05, .05)]
    for i, c in enumerate(cols):
        s[:, i * W // 6:(i + 1) * W // 6] = c
    return s * (0.2 + 0.8 * (y / H))[..., None]


def sensor(bits, black, pattern):
    m = np.array(CM).reshape(3, 3) @ np.array([[.4124564, .3575761, .1804375], [.2126729, .7151522, .072175], [.0193339, .119192, .9503041]])
    m /= m.sum(1, keepdims=True)
    cam = np.clip(scene() @ m.T, 0, 1) * NEUTRAL
    white = (1 << bits) - 1
    out = np.zeros((H, W))
    for i, c in enumerate(pattern):
        out[i // 2::2, i % 2::2] = cam[i // 2::2, i % 2::2, c]
    return np.round(out * (white - black) + black).astype(np.uint16), white


def lens(v, h, corner):
    """How much light the made-up lens lets through; a little different for each sensor color."""
    return 1 / (1 + (1.5 + corner / 4) * ((v - .5) ** 2 + (h - .5) ** 2))


def shaded(a, black):
    y, x = np.mgrid[0:H, 0:W]
    return np.round((a - black) * lens((y + .5) / H, (x + .5) / W, (y % 2) * 2 + x % 2) + black).astype(np.uint16)


def gain_maps():
    b = struct.pack('>I', 4)
    for c in range(4):
        v, h = np.mgrid[0:25, 0:33]
        g = (1 / lens(v / 24, h / 32, c)).astype('>f4').tobytes()
        d = struct.pack('>10I4dI', c // 2, c % 2, H, W, 0, 1, 2, 2, 25, 33, 1 / 24, 1 / 32, 0, 0, 1) + g
        b += struct.pack('>4I', 9, 0x01030000, 0, len(d)) + d
    return b


def pack(a, bits):
    if bits == 16:
        return a.astype('<u2').tobytes()
    b = np.unpackbits(a.astype('>u2').reshape(a.shape + (1,)).view(np.uint8), axis=-1)[..., 16 - bits:]
    return b''.join(np.packbits(r.reshape(-1)).tobytes() for r in b)


def dng(path, bits=16, black=0, pattern=(0, 1, 1, 2), how='strips', orientation=1, preview=0, area=None, shade=False):
    a, white = sensor(bits, black, pattern)
    if shade:
        a = shaded(a, black)
    blob, entries = io.BytesIO(), []
    blob.write(b'\0' * 8)

    def add(d):
        at = blob.tell(); blob.write(d); blob.write(b'\0' * (len(d) & 1)); return at

    S = [(256, 4, [W]), (257, 4, [H]), (258, 3, [bits]), (262, 3, [32803]), (277, 3, [1]),
         (33421, 3, [2, 2]), (33422, 1, list(pattern)), (50714, 4, [black]), (50717, 4, [white])]
    if area:
        S.append((50829, 4, list(area)))
    if shade:
        S.append((51009, 7, list(gain_maps())))
    if how == 'strips':
        rows = 64
        d = [pack(a[i:i + rows], bits) for i in range(0, H, rows)]
        S += [(259, 3, [1]), (278, 4, [rows]), (273, 4, [add(x) for x in d]), (279, 4, [len(x) for x in d])]
    else:
        tw, th, d = 256, 256, []
        for y in range(0, H, th):
            for x in range(0, W, tw):
                t = np.pad(a[y:y + th, x:x + tw], ((0, th - min(th, H - y)), (0, tw - min(tw, W - x))), 'edge')
                # two interleaved components, as cameras do; 'ljpeg2' joins two sensor rows per JPEG row
                t = t.reshape(th, tw // 2, 2) if how == 'ljpeg' else t.reshape(th // 2, tw, 2)
                d.append(lj92(t, bits))
        S += [(259, 3, [7]), (322, 4, [tw]), (323, 4, [th]), (324, 4, [add(x) for x in d]), (325, 4, [len(x) for x in d])]
    main = [(274, 3, [orientation]), (50706, 1, [1, 4, 0, 0]), (50708, 2, list(b'Test\0')),
            (50721, 10, CM), (50778, 3, [21]), (50728, 5, list(NEUTRAL))]
    if preview:
        j = io.BytesIO()
        Image.fromarray((np.clip(scene(), 0, 1) ** (1 / 2.2) * 255).astype(np.uint8)).resize((preview, preview * 3 // 4)).save(j, 'JPEG')
        sub = write_ifd(blob, S, add)
        main += [(256, 4, [preview]), (257, 4, [preview * 3 // 4]), (258, 3, [8, 8, 8]), (259, 3, [7]), (262, 3, [6]), (277, 3, [3]),
                 (278, 4, [preview]), (273, 4, [add(j.getvalue())]), (279, 4, [len(j.getvalue())]), (330, 4, [sub]), (254, 4, [1])]
    else:
        main += S
    at = write_ifd(blob, main, add)
    b = bytearray(blob.getvalue())
    b[:8] = struct.pack('<2sHI', b'II', 42, at)
    open(path, 'wb').write(b)


def write_ifd(blob, tags, add):
    rows = []
    for t, k, v in sorted(tags):
        if k in (5, 10):
            d = b''.join(struct.pack('<ii', round(x * 10000), 10000) for x in v)
        else:
            d = struct.pack('<%d%s' % (len(v), {1: 'B', 2: 'B', 7: 'B', 3: 'H', 4: 'I'}[k]), *v)
        rows.append(struct.pack('<HHI', t, k, len(v)) + (d.ljust(4, b'\0') if len(d) <= 4 else struct.pack('<I', add(d))))
    return add(struct.pack('<H', len(rows)) + b''.join(rows) + b'\0' * 4)


def lj92(t, bits):
    """A plain lossless JPEG encoder: predictor 1, two components, one table."""
    h, w, n = t.shape
    t = t.astype(np.int32)
    p = np.empty_like(t)
    p[:, 1:] = t[:, :-1]
    p[1:, 0] = t[:-1, 0]
    p[0, 0] = 1 << (bits - 1)
    diff = ((t - p + 32768) & 65535) - 32768
    out, acc, have = bytearray(), 0, 0
    # codes of 5 bits for the 17 lengths
    for v in diff.reshape(-1).tolist():
        k = 16 if v == -32768 else abs(v).bit_length()
        acc = acc << 5 | k; have += 5
        if 0 < k < 16:
            acc = acc << k | (v if v > 0 else v + (1 << k) - 1); have += k
        while have >= 8:
            b = acc >> (have - 8) & 255; have -= 8; out.append(b)
            if b == 255: out.append(0)
        acc &= (1 << have) - 1
    if have:
        b = (acc << (8 - have) | (1 << (8 - have)) - 1) & 255; out.append(b)
        if b == 255: out.append(0)
    table = bytes([0, 0, 0, 0, 0, 17] + [0] * 11) + bytes(range(17))
    comp = b''.join(bytes([i, 0x11, 0]) for i in range(n))
    scan = b''.join(bytes([i, 0]) for i in range(n))
    return (b'\xff\xd8\xff\xc4' + struct.pack('>H', 2 + len(table)) + table
            + b'\xff\xc3' + struct.pack('>HBHHB', 8 + 3 * n, bits, h, w, n) + comp
            + b'\xff\xda' + struct.pack('>HB', 6 + 2 * n, n) + scan + b'\x01\0\0' + bytes(out) + b'\xff\xd9')


def check(name, out, tool, **k):
    path = os.path.join(out, name + '.dng')
    dng(path, **k)
    info = subprocess.run(tool + ['develop', path, '600', path + '.ppm'], capture_output=True, text=True, check=True).stdout.strip()
    ours = np.asarray(Image.open(path + '.ppm')).astype(float)
    # the colors LibRaw gets, without its own brightening; ours is compared after undoing the gain
    if k.get('shade'):   # LibRaw leaves lens shading alone: compare with the scene without it
        path += '.flat.dng'
        dng(path, **dict(k, shade=False))
    with rawpy.imread(path) as r:
        lib = r.postprocess(half_size=True, use_camera_wb=True, no_auto_bright=True, gamma=(1, 1), output_bps=16) / 65535
    lin = np.where(ours <= 10.31, ours / 255 / 12.92, ((ours / 255 + .055) / 1.055) ** 2.4)
    if k.get('orientation') == 6: lib, lin = np.rot90(lib), np.rot90(lin)
    hh, ww = min(lib.shape[0], lin.shape[0]), min(lib.shape[1], lin.shape[1])
    worst = 0
    if k.get('shade'):   # the gray bar must be even from the middle to the edge
        gray = slice(ww * 9 // 12 - 9, ww * 9 // 12 + 9)
        ratio = lin[:, gray, 1].mean(1)[20:hh - 20] / lib[:, gray, 1].mean(1)[20:hh - 20]
        assert np.ptp(ratio) / ratio.mean() < 0.02, 'lens shading left over'
    band = lib[hh // 2:hh * 5 // 8, :ww]; mine = lin[hh // 2:hh * 5 // 8, :ww]
    gain = np.median(mine[:, ww * 9 // 12]) / np.median(band[:, ww * 9 // 12])
    for i in range(6):
        c = ww * (2 * i + 1) // 12
        worst = max(worst, np.abs(np.median(mine[:, c - 9:c + 9], (0, 1)) / gain - np.median(band[:, c - 9:c + 9], (0, 1))).max())
    print('%-12s %s  gain %.2f  worst difference %.4f' % (name, info, gain, worst))
    assert worst < 0.02, name


if __name__ == '__main__':
    out = sys.argv[1]
    here = os.path.dirname(os.path.abspath(__file__))
    subprocess.run(['dotnet', 'build', '-c', 'Release', '-v', 'q', '--nologo', here], check=True)
    tool = ['dotnet', os.path.join(here, 'bin', 'Release', 'net8.0', 'Tests.dll')]
    check('16bit', out, tool)
    check('10bit', out, tool, bits=10, black=64, pattern=(2, 1, 1, 0))
    check('12bit', out, tool, bits=12, black=256, pattern=(1, 0, 2, 1), orientation=6)
    check('14bit', out, tool, bits=14, black=512)
    check('ljpeg', out, tool, bits=10, black=64, how='ljpeg', pattern=(2, 1, 1, 0), preview=640)
    check('ljpeg-rows', out, tool, bits=14, black=512, how='ljpeg2')
    check('shading', out, tool, bits=14, black=512, shade=True, pattern=(2, 1, 1, 0))
    check('area', out, tool, bits=12, black=256, area=(3, 5, 893, 1195), pattern=(1, 2, 0, 1))
    subprocess.run(tool + ['checks'], env=dict(os.environ, DNG=os.path.join(out, 'shading.dng')), check=True)
    print('all good')
