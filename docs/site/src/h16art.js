// Static, cacheable 1000 × 520 backdrop. A local seed keeps the sky and the
// water identical across redraws without consuming the experiment's RNG.
function h16Landscape(ctx) {
  ctx.save();
  try {
    let seed = 0x35ce1;
    const rand = () => (seed = seed * 16807 % 2147483647) / 2147483647;
    const tau = 2 * Math.PI;
    const rect = (x, y, w, h, color) => {
      ctx.fillStyle = color;
      ctx.fillRect(x, y, w, h);
    };
    const fill = (d, color) => {
      ctx.fillStyle = color;
      ctx.fill(new Path2D(d));
    };
    const stroke = (d, color, width = 1) => {
      ctx.strokeStyle = color;
      ctx.lineWidth = width;
      ctx.stroke(new Path2D(d));
    };
    function wash(y0, y1, ...colors) {
      const g = ctx.createLinearGradient(0, y0, 0, y1);
      colors.forEach((c, i) => g.addColorStop(i / (colors.length - 1), c));
      return g;
    }
    function glow(x, y, width, height, color) {
      ctx.save();
      ctx.translate(x, y);
      ctx.scale(width, height);
      const g = ctx.createRadialGradient(0, 0, 0, 0, 0, 1);
      g.addColorStop(0, color);
      g.addColorStop(1, color.slice(0, 7) + '00');
      rect(-1, -1, 2, 2, g);
      ctx.restore();
    }
    function dot(x, y, radius, color) {
      const disk = new Path2D();
      disk.arc(x, y, radius, 0, tau);
      ctx.fillStyle = color;
      ctx.fill(disk);
      return disk;
    }
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    rect(0, 0, 1000, 520, wash(0, 235, '#090f23', '#1a2041', '#393861', '#58537a'));
    glow(315, 122, 356, 194, '#7d9ce443');
    glow(813, 138, 242, 73, '#dd9ca729');
    for (let i = 0; i < 540; i++) {
      const x = 1000 * rand(), y = 160 * rand();
      const r = .17 + Math.pow(rand(), 5) * .73;
      if (r > .78) glow(x, y, 4, 4, '#bbdbff3d');
      dot(x, y, r, r < .6 ? '#d9e1fc62' : '#f1e4cbb0');
    }

    // Fine cloud banks with a luminous upper edge and a soft underpainting.
    function mist(x, y, width, height, color) {
      glow(x, y, width, height, color);
      for (let i = 0; i < 18; i++) {
        const t = rand() * 2 - 1;
        const w = width * (.08 + .39 * rand());
        const h = height * (.035 + .18 * rand());
        const u = x + width * .78 * t, v = y + (rand() - .56) * height - 2 * t;
        glow(u, v, w, h, color);
      }
    }
    glow(305, 65, 149, 142, '#b1d3ff37');
    glow(305, 65, 64, 64, '#e3eaff52');
    glow(305, 65, 32, 32, '#fff7db88');
    const moon = dot(305, 65, 21, wash(44, 86, '#fff5d9', '#e6e3ec', '#bcc6e8'));
    ctx.save();
    ctx.clip(moon);
    for (let i = 0; i < 75; i++) {
      const r = Math.sqrt(rand()) * 22, a = rand() * tau;
      dot(305 + Math.cos(a) * r, 65 + Math.sin(a) * r, rand() * 5, '#9f9ab71a');
    }
    ctx.restore();
    mist(235, 80, 134, 13, '#c8c8ec1f');
    mist(450, 87, 135, 12, '#a8b4dc12');
    mist(773, 78, 123, 10, '#ffd2b611');

    // Each ridge has a composed silhouette. Subdivide in place to get broken
    // rock edges, then lay a few angular washes down the moon-facing slopes.
    function ridge(points, top, foot, base, roughness) {
      const outline = new Path2D();
      outline.moveTo(...points[0]);
      function crag(x, y, u, v, spread) {
        if (u - x < 3) { outline.lineTo(u, v); return; }
        const m = (u + x) / 2, n = (v + y) / 2 + (rand() - .5) * spread;
        crag(x, y, m, n, spread * .63);
        crag(m, n, u, v, spread * .63);
      }
      for (let i = 1; i < points.length; i++) crag(...points[i - 1], ...points[i], roughness);
      outline.lineTo(1002, base);
      outline.lineTo(-2, base);
      outline.closePath();
      const y0 = Math.min(...points.map(p => p[1]));
      ctx.fillStyle = wash(y0, base, top, foot);
      ctx.fill(outline);
      ctx.save();
      ctx.clip(outline);
      for (let i = 1; i < points.length - 1; i++) {
        const [x, y] = points[i];
        if (points[i - 1][1] < y || points[i + 1][1] < y) continue;
        const sign = x < 305 ? 1 : -1;
        const length = (base - y) * .76;
        for (let j = 0; j < 9; j++) {
          const u = x + sign * rand() * 38, v = y + rand() * 25;
          const w = sign * (8 + rand() * 28), h = length * (.35 + .7 * rand());
          fill(`M${u} ${v - 13}l${w * .4} ${h * .5}l${w} ${h * .5}l${-w * 1.3} ${-h * .4}Z`,
            j % 3 ? '#92ade812' : '#080f2a19');
        }
      }
      ctx.restore();
    }
    ridge([[-2,82],[61,95],[130,77],[176,117],[200,106],[264,153],[346,128],[380,136],
      [426,101],[450,114],[473,96],[525,145],[553,132],[580,151],[648,110],[677,120],
      [712,87],[741,111],[763,107],[827,143],[945,64],[1002,89]],
      '#32385d', '#626084', 228, 16);
    mist(449, 149, 227, 33, '#c7c4f11b');
    mist(735, 124, 154, 15, '#ffcdb219');
    ridge([[-2,101],[86,138],[151,111],[193,154],[215,151],[274,183],[327,167],
      [352,175],[394,145],[472,191],[543,166],[607,195],[664,159],[701,164],
      [789,120],[823,135],[868,104],[910,140],[1002,97]],
      '#1a2445', '#42486d', 248, 16);
    mist(209, 184, 199, 29, '#a6b8ea1e');
    mist(567, 192, 308, 28, '#abbbe615');

    // Distant observatory, with stacked swept eaves and narrow lit bays.
    function pavilion(x, y, scale, floors) {
      ctx.save();
      ctx.translate(x, y);
      ctx.scale(scale, scale);
      for (let i = 0; i < floors; i++) {
        const k = 1 - i * .13;
        ctx.save();
        ctx.translate(0, -i * 18);
        ctx.scale(k, 1);
        rect(-21, -15, 42, 16, '#141b34');
        rect(-20, -12, 40, 9, '#493445');
        for (let j = -4; j <= 4; j++) {
          rect(j * 4.3 - 1.4, -11, 2.8, 6.6, rand() > .32 ? '#e9ab71' : '#915459');
        }
        rect(-25, -3, 50, 2, '#252038');
        rect(-24, -3, 48, .65, '#dea274a1');
        const roof = 'M-34 -20Q-28 -13 -9 -23L-5 -25L5 -25L9 -23Q28 -13 34 -20';
        fill(roof + 'Q29 -12 17 -13L-17 -13Q-29 -12 -34 -20Z', '#111830');
        stroke(roof, '#9686a3', .75);
        stroke('M-32 -18Q-27 -13 -18 -14H18Q27 -13 32 -18', '#dfa37d92', .75);
        dot(-33, -20, 1, '#e4bc8d');
        dot(33, -20, 1, '#e4bc8d');
        ctx.restore();
      }
      const peak = -18 * floors - 7;
      fill(`M-7 ${peak}l7 -7 7 7Z`, '#141b34');
      rect(-.7, peak - 16, 1.4, 12, '#171d36');
      dot(0, peak - 12, 1.5, '#d4a57c');
      glow(0, -8, 46, 20, '#ec99672d');
      ctx.restore();
    }
    pavilion(831, 149, .55, 1);
    pavilion(883, 141, .98, 3);
    pavilion(936, 148, .66, 2);
    ridge([[-2,89],[34,98],[79,145],[102,135],[165,192],[200,183],[259,221],
      [336,203],[430,231],[507,216],[598,236],[695,200],[730,211],[790,169],
      [838,146],[884,136],[944,146],[1002,102]],
      '#10182e', '#2b3656', 280, 14);
    mist(814, 172, 151, 19, '#aeb9e61b');
    mist(364, 236, 340, 26, '#a6bcef1e');
    mist(749, 239, 248, 16, '#cdb9ee14');

    // Lake and broken reflections. Keep the centre low-contrast so that the
    // experiment's highlights and moving shapes remain legible at a glance.
    rect(0, 265, 1000, 145, wash(265, 404, '#303859', '#192642', '#10182e', '#0c1124'));
    mist(412, 265, 502, 17, '#a2bbe516');
    for (let i = 0; i < 970; i++) {
      const y = 267 + rand() * 136;
      rect(1000 * rand(), y, 1 + rand() * 20, .25 + .5 * rand(), i % 2 ? '#030e261f' : '#96addc12');
    }
    function reflection(x, y, length, width, color) {
      glow(x, y + length * .25, width, length * .74, color + '19');
      for (let i = 0; i < 110; i++) {
        const t = Math.pow(rand(), 1.8);
        const w = width * (.3 + t);
        const u = x + (rand() + rand() - 1) * w;
        rect(u - w * .22, y + t * length, rand() * w * .49 + .8, .3 + rand() * .7,
          color + (i % 6 ? '27' : '55'));
      }
    }
    reflection(305, 267, 132, 49, '#b1cafa');
    function shore(left) {
      ctx.save();
      if (!left) { ctx.translate(1000, 0); ctx.scale(-1, 1); }
      const y = left ? 285 : 274;
      ctx.translate(0, y);
      fill('M0 -106L43 -65L58 -67L93 -39L95 -22L165 -12L205 -4L204 0H0Z', '#10182d');
      pavilion(98, -17, .67, 1);
      pavilion(136, -11, .4, 1);
      for (let i = 0; i < 22; i++) {
        const u = 35 + rand() * 148, v = -4 - rand() * 5;
        rect(u, v, 1.8, 1.35, '#e0aa79');
        glow(u + 1, v, 8, 5, '#fdab6038');
      }
      reflection(98, 1, 81, 21, '#e39962');
      reflection(137, 1, 40, 13, '#f7be7b');
      ctx.restore();
    }
    shore(true);
    shore(false);
    // A sliver of dark, inlaid stone across the bottom of the view.
    rect(0, 396, 1000, 124, wash(396, 520, '#27273e', '#131729', '#090d1e'));
    rect(0, 396, 1000, 1, '#a6abc383');
    rect(0, 400, 1000, 2, '#0c1022');
    rect(0, 403, 1000, .75, '#c39c6657');
    for (let i = -5; i <= 5; i++) {
      const u = 500 + (i + .5) * 113;
      stroke(`M${u} 404L${500 + (u - 500) * 2.25} 520`, '#060b194d');
    }
    const vignette = ctx.createRadialGradient(500, 185, 102, 500, 210, 532);
    vignette.addColorStop(0, '#06081b00');
    vignette.addColorStop(.8, '#050b1f22');
    vignette.addColorStop(1, '#040819a6');
    rect(0, 0, 1000, 520, vignette);
  } finally {
    ctx.restore();
  }
}
