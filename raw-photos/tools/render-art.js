// Renders ../art into the phone app's tiles, icons and splash screen and the catalog icon (needs
// Playwright's Chromium): node render-art.js
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const assets = path.join(root, 'app-uwp', 'RawPhotos', 'Assets');
const uri = name => 'data:image/svg+xml;base64,' + fs.readFileSync(path.join(root, 'art', name)).toString('base64');
const PLATE = '#481414';

const box = (left, top, width, height, more) =>
  `position:absolute;left:${left}px;top:${top}px;width:${width}px;height:${height}px;${more || ''}`;
const img = (name, left, top, width, height) => `<img src="${uri(name)}" style="${box(left, top, width, height)}">`;

// the icon with its background, from the drawing made for that size
function plated(side) {
  if (side === 16) return img('icon-16.svg', 0, 0, 16, 16);
  if (side === 20) return img('icon-24.svg', -2, -2, 24, 24);
  if (side === 24) return img('icon-24.svg', 0, 0, 24, 24);
  // a unit of side / 32 keeps the edges on whole pixels, or close to it
  if (side <= 64) return `<div style="${box(0, 0, side, side, `background:${PLATE}`)}"></div>` + bare(side, side, side / 32);
  return img('icon.svg', 0, 0, side, side);
}

// the picture alone with film holes `unit` px wide, its monitor in the middle; the tile gives the background
function bare(w, h, unit) {
  return img('picture.svg', Math.round((w - 24 * unit) / 2), Math.round((h - 24 * unit) / 2), 25 * unit, 24 * unit);
}

(async () => {
  const browser = await chromium.launch();
  const page = await browser.newPage({ deviceScaleFactor: 1 });
  const draw = async (w, h, html) => {
    await page.setViewportSize({ width: w, height: h });
    await page.setContent(`<html><body style="margin:0;overflow:hidden;background:transparent">${html}</body></html>`);
    await page.waitForFunction(() => [...document.images].every(i => i.complete && i.naturalWidth));
    return page.screenshot({ omitBackground: true });
  };
  const save = (dir, name, data) => fs.writeFileSync(path.join(dir, name), data);

  for (const [s, k] of [[100, 1], [200, 2], [400, 4]]) {
    const tile = async (name, w, h, unit) => save(assets, `${name}.scale-${s}.png`, await draw(w * k, h * k, bare(w * k, h * k, unit * k)));
    await tile('Square150x150Logo', 150, 150, 3);
    await tile('Square71x71Logo', 71, 71, 2);
    await tile('Square44x44Logo', 44, 44, 1.25);
    await tile('SplashScreen', 620, 300, 6);
    save(assets, `StoreLogo.scale-${s}.png`, await draw(50 * k, 50 * k, img('icon.svg', 0, 0, 50 * k, 50 * k)));
  }
  // the app list and taskbar icon at exact sizes; the drawing brings its own background either way
  for (const t of [16, 24, 32, 48, 256]) {
    const png = await draw(t, t, plated(t));
    save(assets, `Square44x44Logo.targetsize-${t}.png`, png);
    save(assets, `Square44x44Logo.targetsize-${t}_altform-unplated.png`, png);
  }
  save(path.join(root, 'art'), 'catalog.png', await draw(360, 360, plated(360)));
  await browser.close();
})();
