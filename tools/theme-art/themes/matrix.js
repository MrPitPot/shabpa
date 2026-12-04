'use strict';
const L = require('../lib');
const { f } = L;

// The Matrix theme uses Latin digits, independently of the app language.
const GLYPHS = '0123456789';
function column(r, n, size, { head = '#f0fff4', body = '#3cff7a', dim = .05 } = {}) {
  let s = '';
  for (let k = 0; k < n; k++) {
    const t = k / (n - 1);                    // 0 at the top (oldest), 1 at the head
    const isHead = k === n - 1;
    const op = isHead ? 1 : dim + (1 - dim) * Math.pow(t, 1.6);
    const ch = GLYPHS[Math.floor(r() * GLYPHS.length)];
    s += `<text x="${size * .6}" y="${f(size * (k + 1) * 1.05)}" font-size="${size}" fill="${isHead ? head : body}" fill-opacity="${f(op)}" text-anchor="middle">${ch}</text>`;
  }
  return s;
}
function build() {
  const W = 2400, H = 1200, r = L.rng(1010);
  const c = L.canvas(W, H), b = c.b;
  b.push(`<rect width="${W}" height="${H}" fill="${c.g('bg', [[0, '#010603'], [.6, '#02110a'], [1, '#04200f']])}"/>`);
  const font = `font-family="DejaVu Sans, Tahoma, sans-serif" font-weight="bold"`;
  // three depths of still columns: far (tiny, blurred), mid, near-ish; each column a fading run of glyphs
  const depth = (n, size, op, blur) => {
    let s = '';
    for (let i = 0; i < n; i++) {
      const x = r(0, W), len = r.int(8, 30), top = r(-200, H - 100);
      s += `<g transform="translate(${f(x)} ${f(top)})" opacity="${f(op * r(.4, 1))}">${column(r, len, size, { head: '#c8ffd8', body: '#22c85a', dim: .02 })}</g>`;
    }
    return `<g ${font} ${blur ? c.blur(blur) : ''}>${s}</g>`;
  };
  b.push(depth(140, 14, .35, 1.6), depth(70, 22, .45, .8), depth(26, 30, .5, 0));
  // haze: a green glow rising from the bottom and a faint scanline texture
  b.push(c.glow(1200, 1300, 1300, '#1aff6a', .22), c.glow(400, 200, 700, '#0aff5a', .06));
  let scan = '';
  for (let y = 0; y < H; y += 6) scan += `<rect y="${y}" width="${W}" height="2" fill="#000" opacity=".18"/>`;
  b.push(scan);
  const plate = c.finish({ vignette: .7 });

  return { key: 'matrix', scene: 'Matrix', W, H, ax: .5, ay: .5, plate };
}
build.key = 'matrix';
module.exports = build;
