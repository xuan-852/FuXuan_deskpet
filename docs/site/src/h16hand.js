// Right hand, seen from the back. The index pad is the local origin so the
// scene can use its own contact point even when the wrist rolls.
function h16Hand(ctx, x, y, dx, dy, effort) {
  ctx.save();
  try {
    const ink = '#482e50', crease = '#b9788b', pearl = '#fff2df';
    const press = Math.max(0, Math.min(1, effort));
    ctx.translate(x, y);
    ctx.rotate(-.45 + dx * .08 - dy * .025);
    ctx.scale(.94, .89 + dy * .018);
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';

    function tint(x0, y0, x1, y1, ...colors) {
      const g = ctx.createLinearGradient(x0, y0, x1, y1);
      colors.forEach((c, i) => g.addColorStop(i / (colors.length - 1), c));
      return g;
    }
    function paint(d, fill, line, width = 1.15) {
      const path = new Path2D(d);
      if (fill) {
        ctx.fillStyle = fill;
        ctx.fill(path);
      }
      if (line) {
        ctx.strokeStyle = line;
        ctx.lineWidth = width;
        ctx.stroke(path);
      }
    }
    function trace(d, color, width = .8) { paint(d, null, color, width); }
    function nail() {
      paint('M-3 2.8Q0 .9 3.1 2.7L3.4 8Q.3 11.1 -2.9 8.3Z',
        tint(0, 2, 0, 10, '#fff2e8', '#ecb1bc', '#d69aac'), '#ab708a', .55);
      trace('M-2 3.5L-1.9 6.2', '#fff3ee', 1.2);
    }

    // The free fingers fold at different rates. The proximal segments keep
    // their width while the visible lengths of the distal segments shorten.
    function finger(u, v, width, length, angle, curl) {
      ctx.save();
      ctx.translate(u, v);
      ctx.rotate(angle);
      ctx.scale(width, 1);
      const h = length - curl * press;
      const bend = -h * .60;
      const tip = -h;
      paint(`M-7 6C-7 -6 -7.6 ${bend + 6} -6.3 ${bend}
        L-4.6 ${tip + 5}Q-4 ${tip - 1} .8 ${tip}
        Q5.3 ${tip} 5.9 ${tip + 6}L7 ${bend}Q7.7 -8 7 8Z`,
        tint(-6, 0, 7, 0, '#ffd8ca', '#ffe5d8', '#f5c9c8', '#d59eb4'), ink);
      paint(`M-5.7 ${bend + 2}Q-3 ${bend - 4} 5 ${bend - 1}
        L6.7 ${bend + 2}L6.4 5L3.5 5L4 ${bend + 3}Q0 ${bend} -5.7 ${bend + 2}`, '#b172982e');
      trace(`M-3.8 ${bend}q3 -1.8 6 -.5`, crease, .65);
      trace(`M-5 ${bend + 4}L-5.2 -5`, pearl);
      ctx.translate(.6, tip + .2);
      ctx.scale(.88, .77 - .34 * press);
      nail();
      ctx.restore();
    }
    finger(49, 67, .78, 27, .34 - .23 * press, 6);
    finger(36, 61, .94, 37, .15 - .11 * press, 10);
    finger(22, 58, 1, 45, .035 - .065 * press, 12);

    // The thumb opens at its base, behind the web of the index finger.
    ctx.save();
    ctx.translate(5, 84);
    ctx.rotate(-.62 + .28 * press);
    paint('M-10 6Q-10 -2 -9 -10L-8 -24C-7 -35 -4 -42 1 -42Q7 -42 7 -32L8 -19Q11 -7 10 6Z',
      tint(-9, 0, 9, 0, '#ffdfd1', '#f9c8c1', '#c88ea7'), ink);
    paint('M-8 -17Q-4 -24 6 -23L7 -19Q2 -22 -5 -16Z', '#cc87965e');
    trace('M-7 -20Q-4 -22 -1 -22', crease);
    ctx.translate(-1, -41);
    ctx.rotate(.1);
    nail();
    ctx.restore();

    // The index and back of the hand share a continuous outer contour.
    const skin = tint(-4, 45, 51, 69, '#ffe9da', '#ffe2d3', '#f7cdd0', '#dba7bc');
    paint('M0 0C-4 .2 -5.5 4 -5.2 10L-4.4 25Q-5.1 31 -3.6 36L-.7 58'
      + 'Q1.2 69 -5.7 73L-6.8 80Q-4 89 4 97Q11 104 12 121L47 121'
      + 'Q47 103 53 88Q57 74 55 64L48 60L39 56L28 53L19 51L12.4 55'
      + 'Q10 50 9.4 41L8.5 30L7 21L5.4 7Q4.9 .1 0 0Z', skin);
    trace('M0 0C-4 .2 -5.5 4 -5.2 10L-4.4 25Q-5.1 31 -3.6 36L-.7 58Q1.2 69 -5.7 73'
      + 'M-6.8 80Q-4 89 4 97Q11 104 12 121M47 121Q47 103 53 88Q57 74 55 64'
      + 'M12.4 55Q10 50 9.4 41L8.5 30L7 21L5.4 7Q4.9 .1 0 0', ink);
    paint('M4.5 7L7.7 30L9 41Q9.9 51 13 56L10 62L6 40L5.8 33L-.6 31L5 29Z', '#d6879954');
    paint('M54 65Q56 79 51 91L46 112L10 112L7 101L36 94Q48 83 49 70Z', '#9a63934f');
    paint('M-5.6 77Q3 89 9 86Q13 82 12 74Q15 95 24 100L7 99Q-2 89 -5.6 77Z', '#f2b3b050');
    paint('M1 56L7 53L12 62L9 84Z M18 57L24 54L23 82Z M33 60L38 60L33 82Z', '#fff6e659');
    trace('M-3.6 11L-2 28M-1.5 36L.7 52M20 57L22 56M35 61L37 61', pearl, 1.3);
    trace('M-2 18Q.4 17 3.5 17.3M-2.7 30Q.7 28.5 4 29M-.8 32Q.8 31.3 2 31.7'
      + 'M4 58Q7 55 10 57M16 58L14.5 65M29 59L28 64M43 63L42 67', '#bf84965e');
    nail();

    // Silk folds and a bound cuff with a small cloisonné clasp.
    const silk = tint(-6, 132, 71, 150, '#7973ae', '#473975', '#302654', '#604985', '#201b45');
    const gold = tint(1, 94, 54, 118, '#95623e', '#ffda91', '#ffe8b3', '#b47752', '#ffe5a5');
    paint('M7 108Q-1 133 -24 152L-10 162Q-22 195 -54 288L125 288L75 161L83 148'
      + 'Q61 132 51 102Z', silk, '#180e34', 1.5);
    paint('M9 115Q0 139 -20 152L10 144L-17 225L22 160L27 121Z', '#b2a5df53');
    paint('M54 117L75 149L50 141L77 213L35 150Z', '#181538a8');
    trace('M5 124Q-1 139 -19 152L13 147L-21 243M58 121Q63 133 77 148L55 143L96 263', '#d3a370', 1.6);
    trace('M11 125Q10 132 1 141L19 136L8 163M53 123L63 139L51 136L58 162', '#dcc4f0', .95);
    paint('M3 99Q25 90 53 96L59 125Q28 119 0 129Z', '#261d48', ink);
    paint('M3 100Q25 91 53 97L55 108Q19 101 2 113Z', silk);
    trace('M3 100Q25 91 53 97M1 126Q25 117 58 123', gold, 2.5);
    trace('M2 104Q25 95 53 101M1 122Q25 113 57 119', '#e7af75', .8);
    paint('M5 110L20 105L28 89L37 103L54 108L37 114L29 131L21 116Z', '#2c2043', gold, 1.5);
    paint('M18 109L28 95L39 108L29 122Z', gold);
    paint('M21 109L28 99L36 108L29 118Z', '#47346e');
    paint('M21 109L28 99L29 110L36 108L29 118L29 110Z', '#ad87cc');
    trace('M24 106L28 101', pearl, 1.35);
  } finally {
    ctx.restore();
  }
}
