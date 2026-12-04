'use strict';

const authored = (w, h) => ({ w, h });
const enterExit = [[0, 0], [.05, 1], [.94, 1], [1, 0]];
const edge = (left) => left ? [.045, .23] : [.77, .955];

const presets = {
  rainglass: (base) => {
    const lenses = ['lensBlue', 'lensWarm', 'lensSlate'];
    const sprites = {
      ...Object.fromEntries(lenses.map((name) => [name, authored(64, 170)])),
      trail: authored(64, 200),
    };
    const layers = lenses.map((sprite, index) => ({
      sprite, n: 5, x: [[.21, .5], [.44, .75], [.55, .91]][index], y: [.02, .44],
      size: [17, 26], op: [.49, .85],
      move: {
        dur: [6.8, 12.2],
        xKeys: [[0, 0], [.22, 8], [.4, 8], [.67, -11], [.77, -9], [1, 16]],
        yKeys: [[0, 0], [.18, 19], [.4, 20], [.67, 175], [.77, 181], [1, 495]],
        scaleYKeys: [[0, .68], [.39, .64], [.56, .98], [.76, .72], [1, 1.1]],
      },
      fade: [[0, 0], [.13, 1], [.88, 1], [1, 0]],
    }));
    // Two synchronized pairs: the companion arrives at the main drop at 46%,
    // the larger lens accelerates and stretches, and its wet trace fades afterward.
    for (const [x, y, side, sprite, dur, phase] of [
      [990, 260, 1, 'lensBlue', 8.6, .20],
      [1585, 335, -1, 'lensWarm', 11.2, .47],
    ]) {
      layers.push(
        { sprite: 'trail', at: [[x + 21 * side, y + 376]], size: 108, phase, op: .6, fadeDur: dur,
          fade: [[0, 0], [.55, 0], [.71, .66], [.88, .31], [1, 0]] },
        { sprite, at: [[x, y]], size: 36, phase, op: .95,
          move: { dur, xKeys: [[0, 0], [.31, 8 * side], [.46, 9 * side], [.71, 27 * side], [1, 40 * side]],
            yKeys: [[0, 0], [.31, 88], [.46, 98], [.64, 210], [.83, 480], [1, 715]],
            scaleXKeys: [[0, .84], [.43, .84], [.5, 1.22], [.8, 1.04], [1, .95]],
            scaleYKeys: [[0, .64], [.42, .69], [.56, 1.29], [.79, 1.48], [1, 1.07]] },
          fade: [[0, 0], [.10, 1], [.89, 1], [1, 0]] },
        { sprite, at: [[x + 76 * side, y + 36]], size: 23, phase, op: .8,
          move: { dur, xKeys: [[0, 0], [.21, -19 * side], [.46, -67 * side], [1, -67 * side]],
            yKeys: [[0, 0], [.29, 34], [.46, 62], [1, 62]],
            scaleYKeys: [[0, .62], [.42, .93], [1, 1]] },
          fade: [[0, 0], [.1, 1], [.43, 1], [.48, 0], [1, 0]] },
      );
    }
    return { ...base, sprites, layers };
  },

  dunes: (base) => ({
    ...base,
    layers: [
      { sprite: 'star', n: 12, x: [.04, .97], y: [.04, .41], size: [6, 14], op: [.23, .42] },
      { sprite: 'star', n: 7, x: [.11, .94], y: [.08, .47], size: [7, 16], op: [.18, .46],
        twinkle: { lo: .42, hi: .85, dur: [6, 12] } },
      { sprite: 'sand', n: 4, x: [.29, 1.12], y: [.54, .58], size: [260, 460], squash: .36, rot: -8,
        op: [.23, .5], move: { dx: [-440, -280], dy: [8, 39], dur: [10, 16] },
        fade: [[0, 0], [.25, 1], [.65, 1], [1, 0]] },
    ],
  }),

  lanternfest: (base) => {
    const layers = [
      { sprite: 'sky', n: 11, x: [.04, .96], y: [1.01, 1.12], size: [27, 55], op: [.34, .68],
        move: { dx: [-140, 105], dy: [-1580, -1460], dur: [18, 26] },
        sway: { x: [14, 25], dur: [4, 7] }, wag: { deg: [1.5, 3.2], dur: [3.2, 6] },
        twinkle: { lo: .78, hi: .99, dur: [1.7, 3.3] }, fade: enterExit },
      { sprite: 'sky', n: 6, x: [.08, .92], y: [1.02, 1.12], size: [64, 105], op: [.65, .92],
        move: { dx: [-140, 90], dy: [-1660, -1540], dur: [13.5, 20] },
        sway: { x: [27, 56], dur: [3.7, 7.7] }, wag: { deg: [1.9, 4], dur: [2.4, 4.8] },
        twinkle: { lo: .85, hi: 1, dur: [2.1, 3.6] }, fade: enterExit },
    ];
    for (const [x, size, phase, dx, dur] of [[820, 186, .18, 105, 13.5], [1520, 235, .62, -75, 15.8]]) {
      const motion = {
        at: [[x, 1350]], size, phase,
        move: { dx, dy: -1730, dur },
        sway: { x: 48, dur: 4.5 }, wag: { deg: 4.6, dur: 3.3 }, fade: enterExit,
      };
      layers.push(
        { sprite: 'paper', ...motion, op: .94 },
        { sprite: 'flame', ...motion, op: .73, twinkle: { lo: .44, hi: .94, dur: 1.7 } },
      );
    }
    return { ...base, sprites: { sky: base.sprites.sky, paper: authored(192, 230), flame: authored(192, 230) }, layers };
  },

  persepolis: (base) => ({
    ...base,
    sprites: { glowStoneA: authored(600, 300), glowStoneB: authored(600, 300), glowStoneC: authored(600, 300) },
    layers: [
      ...['glowStoneA', 'glowStoneB', 'glowStoneC'].map((sprite, index) => ({
        sprite, at: [[1200, 600]], size: 2400, phase: [.17, .50, .83][index],
        op: .77, fadeDur: 14.5,
        fade: [[0, 0], [.12, 0], [.32, .81], [.49, 1], [.64, .5], [.81, 0], [1, 0]],
      })),
    ],
  }),

  matrix: (base) => {
    const sprites = {};
    const layers = [];
    for (let i = 0; i < 6; i++) {
      const names = [`digit${i}`, `digit${i}a`, `digit${i}b`];
      const length = i < 3 ? 15 + i * 4 : 12 + (i - 3) * 3;
      for (const name of names) sprites[name] = authored(40, length * 30 + 8);
      const far = i >= 3;
      for (const left of [true, false]) {
        layers.push({
          sprite: names, frames: { fps: 1.6 }, n: far ? 3 : 2, viewportX: true, x: edge(left),
          y: far ? [-.64, -.4] : [-.62, -.4],
          size: far ? [14, 23] : [25, 38], op: far ? [.21, .51] : [.62, .94],
          move: { dx: 0, dy: [1920, 2150], dur: far ? [8, 15] : [5, 10] },
          fade: enterExit, fps: 16,
        });
      }
    }
    return { ...base, sprites, layers };
  },
};

module.exports = (theme) => presets[theme.key]?.(theme) ?? theme;
