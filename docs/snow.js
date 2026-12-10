// 页面里的这场雪：照着下雪特效（snow）引擎的参数重写的 canvas 演示。
// 关键行为与桌面版对齐：深度分层、环境风、飘摆、落在卡片上沿堆成雪脊（两端收口）、
// 光标是热源（化成缺口 + 湿膜）、地面积雪按百分比堆。
(() => {
  'use strict';

  const reduce = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (reduce) return;

  const canvas = document.getElementById('snow');
  const ctx = canvas.getContext('2d', { alpha: true });
  if (!ctx) return;

  // engine defaults (v2.5.5): Size 9, Quantity 100, Depth 40%
  const SIZE = 7;               // 比桌面版小一号：网页上雪花别抢正文
  const DENSITY = 62;           // flakes per million CSS px²
  const MAX_FLAKES = 220;       // page budget
  const LEDGE_BUCKET = 4;       // px per bucket along a card top
  const LEDGE_MAX = 20;         // px, deepest ridge on a card
  const GROUND_MAX = 26;        // px, deepest ground pile
  const MELT_RADIUS = 64;       // px
  const MELT_WIDE = 1.5;        // 横向 1.5 倍（v2.5.5 的热区形状）
  const MELT_TALL = 0.6;

  let W = 0, H = 0, dpr = 1;
  let flakes = [];
  let mouse = { x: -9999, y: -9999, inside: false };
  let last = performance.now();
  let frame = 0;
  let time = 0;

  /** 一条沿卡片顶边的雪脊 */
  class Ledge {
    constructor(el) {
      this.el = el;
      this.buckets = 0;
      this.h = new Float32Array(0);
      this.wet = new Float32Array(0);
      this.rect = { left: 0, top: 0, right: 0, width: 0 };
      this.measure(true);
    }

    measure(reset) {
      const r = this.el.getBoundingClientRect();
      this.rect = { left: r.left, top: r.top, right: r.right, width: r.width };
      const n = Math.max(2, Math.ceil(r.width / LEDGE_BUCKET) + 1);
      if (reset || n !== this.buckets) {
        this.buckets = n;
        this.h = new Float32Array(n);
        this.wet = new Float32Array(n);
        this.seed();
      }
    }

    /** 一进来就有一层薄雪，别让访客对着光板等半分钟 */
    seed() {
      const n = this.buckets;
      for (let i = 1; i < n - 1; i++) {
        const edge = Math.min(i, n - 1 - i) / 9;
        const s = edge >= 1 ? 1 : edge * edge * (3 - 2 * edge);
        const wave = 0.55 + 0.45 * Math.sin(i * 0.075) * Math.cos(i * 0.019 + 1.3);
        this.h[i] = LEDGE_MAX * 0.5 * s * Math.max(0.05, wave);
      }
    }

    /** 返回 true 表示这一帧有雪花落进来（用于统计，不影响逻辑） */
    deposit(x, mass) {
      const i = Math.round((x - this.rect.left) / LEDGE_BUCKET);
      if (i < 1 || i >= this.buckets - 1) return false;
      this.h[i] = Math.min(LEDGE_MAX, this.h[i] + mass);
      return true;
    }

    step(dt) {
      const h = this.h;
      const n = this.buckets;
      // 坡度松弛：新落的雪摊到邻居，堆成沙丘而不是尖刺
      for (let i = 1; i < n - 1; i++) {
        if (h[i] <= 0.02) continue;
        const d = h[i] - (h[i - 1] + h[i + 1]) * 0.5;
        if (d > 0.35) {
          const move = (d - 0.35) * 0.18;
          h[i] -= move;
          h[i - 1] += move * 0.5;
          h[i + 1] += move * 0.5;
        }
      }
      // 湿膜慢慢干掉
      const dry = Math.min(1, dt * 0.22);
      for (let i = 0; i < n; i++) if (this.wet[i] > 0) this.wet[i] = Math.max(0, this.wet[i] - dry);
    }

    melt(cx, dt) {
      const r = this.rect;
      if (cx < r.left - MELT_RADIUS || cx > r.right + MELT_RADIUS) return;
      const halfW = MELT_RADIUS * MELT_WIDE;
      const reach = MELT_RADIUS * MELT_TALL;
      for (let i = 0; i < this.buckets; i++) {
        const x = r.left + i * LEDGE_BUCKET;
        const dx = (x - cx) / halfW;
        if (dx < -1 || dx > 1) continue;
        const falloff = 1 - dx * dx;
        // 只有雪脊本身够高（在热区高度内）才会被化到
        if (this.h[i] > reach) continue;
        const before = this.h[i];
        this.h[i] = Math.max(0, this.h[i] - dt * 26 * falloff);
        if (before > 0) this.wet[i] = Math.min(1, this.wet[i] + dt * 2.4 * falloff);
      }
    }

    draw() {
      const r = this.rect;
      if (r.width < 8) return;
      const h = this.h;
      const n = this.buckets;
      const shoulder = 22; // 两端收口宽度：盖住卡片 18px 圆角
      let any = false;

      ctx.beginPath();
      ctx.moveTo(r.left, r.top);
      for (let i = 0; i < n; i++) {
        const x = r.left + i * LEDGE_BUCKET;
        let v = h[i];
        if (v > 0) {
          const edge = Math.min(x - r.left, r.right - x) / shoulder;
          const s = edge >= 1 ? 1 : edge <= 0 ? 0 : edge * edge * (3 - 2 * edge);
          v *= s;
          if (v > 0.1) any = true;
        }
        ctx.lineTo(x, r.top - v);
      }
      ctx.lineTo(r.right, r.top);
      ctx.closePath();

      if (any) {
        const g = ctx.createLinearGradient(0, r.top - LEDGE_MAX, 0, r.top + 1);
        g.addColorStop(0, 'rgba(250, 253, 255, 0.97)');
        g.addColorStop(0.55, 'rgba(226, 236, 250, 0.95)');
        g.addColorStop(1, 'rgba(188, 206, 232, 0.92)');
        ctx.fillStyle = g;
        ctx.fill();
      }

      // 湿膜：化开的地方压一层冷色
      let wetAny = false;
      ctx.beginPath();
      for (let i = 0; i < n; i++) {
        if (this.wet[i] < 0.03) continue;
        wetAny = true;
        const x = r.left + i * LEDGE_BUCKET;
        const w = this.wet[i] * 7;
        ctx.rect(x, r.top - 0.5, LEDGE_BUCKET, w);
      }
      if (wetAny) {
        ctx.fillStyle = 'rgba(96, 132, 178, 0.16)';
        ctx.fill();
      }
    }
  }

  /** 屏幕底部的积雪 */
  const ground = {
    buckets: 0,
    h: new Float32Array(0),
    measure() {
      const n = Math.ceil(W / 8) + 1;
      if (n !== this.buckets) {
        this.buckets = n;
        this.h = new Float32Array(n);
        for (let i = 1; i < n - 1; i++) {
          const wave = 0.6 + 0.4 * Math.sin(i * 0.03) * Math.cos(i * 0.011 + 0.7);
          this.h[i] = GROUND_MAX * 0.52 * Math.max(0.1, wave);
        }
      }
    },
    deposit(x, mass) {
      const i = Math.round(x / 8);
      if (i < 1 || i >= this.buckets - 1) return;
      this.h[i] = Math.min(GROUND_MAX, this.h[i] + mass);
    },
    step(dt) {
      const h = this.h, n = this.buckets;
      for (let i = 1; i < n - 1; i++) {
        if (h[i] <= 0.02) continue;
        const d = h[i] - (h[i - 1] + h[i + 1]) * 0.5;
        if (d > 0.5) {
          const move = (d - 0.5) * 0.16;
          h[i] -= move;
          h[i - 1] += move * 0.5;
          h[i + 1] += move * 0.5;
        }
      }
    },
    melt(cx, dt) {
      const halfW = MELT_RADIUS * MELT_WIDE;
      for (let i = 0; i < this.buckets; i++) {
        const x = i * 8;
        const dx = (x - cx) / halfW;
        if (dx < -1 || dx > 1) continue;
        this.h[i] = Math.max(0, this.h[i] - dt * 14 * (1 - dx * dx));
      }
    },
    draw() {
      const n = this.buckets;
      if (!n) return;
      ctx.beginPath();
      ctx.moveTo(-4, H);
      for (let i = 0; i < n; i++) ctx.lineTo(i * 8, H - this.h[i]);
      ctx.lineTo(W + 4, H);
      ctx.closePath();
      const g = ctx.createLinearGradient(0, H - GROUND_MAX, 0, H);
      g.addColorStop(0, 'rgba(248, 252, 255, 0.96)');
      g.addColorStop(1, 'rgba(176, 198, 228, 0.92)');
      ctx.fillStyle = g;
      ctx.fill();
    }
  };

  let ledges = [];

  function rebuildLedges() {
    const els = Array.from(document.querySelectorAll('.card'));
    if (ledges.length !== els.length) {
      ledges = els.map((el) => new Ledge(el));
    } else {
      ledges.forEach((l, i) => { if (l.el !== els[i]) l.el = els[i]; });
      ledges.forEach((l) => l.measure(false));
    }
  }

  function resize() {
    dpr = Math.min(2, window.devicePixelRatio || 1);
    W = window.innerWidth;
    H = window.innerHeight;
    canvas.width = Math.round(W * dpr);
    canvas.height = Math.round(H * dpr);
    canvas.style.width = W + 'px';
    canvas.style.height = H + 'px';
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ground.measure();
    rebuildLedges();
    seedFlakes();
  }

  function flakeCount() {
    const byArea = (DENSITY * (W * H)) / 1e6;
    return Math.max(80, Math.min(MAX_FLAKES, Math.round(byArea)));
  }

  function seedFlakes() {
    const n = flakeCount();
    const old = flakes;
    flakes = new Array(n);
    for (let i = 0; i < n; i++) {
      const prev = old[i];
      flakes[i] = prev || makeFlake(Math.random(), Math.random());
      if (!prev) {
        flakes[i].y = Math.random() * H;
      }
    }
  }

  function makeFlake(depth, x) {
    const d = Math.min(1, Math.max(0.08, depth));
    const r = (SIZE * 0.5) * (0.42 + 0.58 * d);
    return {
      x: x * W,
      y: -10,
      depth: d,
      r,
      vy: (34 + 74 * d) * (0.85 + Math.random() * 0.3),
      swayPhase: Math.random() * Math.PI * 2,
      swayAmp: (1 + 7 * d) * (0.6 + Math.random() * 0.8),
      swaySpeed: 0.6 + Math.random() * 1.4,
      alpha: 0.26 + 0.5 * d,
      seed: Math.random()
    };
  }

  function respawn(f) {
    const d = Math.pow(Math.random(), 1.35); // 远端更多，近端更少
    const nf = makeFlake(d, Math.random());
    f.depth = nf.depth; f.r = nf.r; f.vy = nf.vy;
    f.swayPhase = nf.swayPhase; f.swayAmp = nf.swayAmp;
    f.swaySpeed = nf.swaySpeed; f.alpha = nf.alpha; f.seed = nf.seed;
    f.y = -8 - Math.random() * 40;
    f.x = Math.random() * W;
  }

  function wind(t) {
    return Math.sin(t * 0.07) * 9 + Math.sin(t * 0.023 + 1.7) * 6;
  }

  function meltFlakes(dt) {
    if (!mouse.inside) return;
    const halfW = MELT_RADIUS * MELT_WIDE;
    const halfH = MELT_RADIUS * MELT_TALL * 2.4;
    for (const f of flakes) {
      const dx = (f.x - mouse.x) / halfW;
      const dy = (f.y - mouse.y) / halfH;
      if (dx * dx + dy * dy <= 1) {
        // 被热区吃掉：直接还给大气
        f.y = -8 - Math.random() * 30;
        f.x = Math.random() * W;
      }
    }
  }

  function step(dt) {
    time += dt;
    const w = wind(time);

    for (const f of flakes) {
      const px = f.x, py = f.y;
      f.swayPhase += f.swaySpeed * dt * 1.6;
      f.x += (Math.sin(f.swayPhase) * f.swayAmp + w * (0.25 + 0.75 * f.depth)) * dt;
      f.y += f.vy * dt;

      if (f.x < -20) f.x = W + 15;
      else if (f.x > W + 20) f.x = -15;

      // 落在卡片上沿 → 堆到那条雪脊
      if (ledges.length) {
        for (const l of ledges) {
          const r = l.rect;
          if (f.x < r.left || f.x > r.right) continue;
          if (py <= r.top && f.y >= r.top) {
            const mass = 0.07 + 0.16 * f.depth;
            l.deposit(f.x, mass);
            respawn(f);
            break;
          }
        }
      }

      // 落到屏幕底部
      if (f.y >= H - ground.h[Math.round(f.x / 8)] - 2) {
        ground.deposit(f.x, 0.06 + 0.1 * f.depth);
        respawn(f);
      }
    }

    for (const l of ledges) l.step(dt);
    ground.step(dt);

    if (mouse.inside) {
      for (const l of ledges) l.melt(mouse.x, dt);
      ground.melt(mouse.x, dt);
      meltFlakes(dt);
    }
  }

  function draw() {
    ctx.clearRect(0, 0, W, H);
    ground.draw();
    for (const l of ledges) l.draw();

    // 雪花：靠近的更亮更实
    ctx.save();
    for (const f of flakes) {
      const a = f.alpha;
      ctx.beginPath();
      ctx.arc(f.x, f.y, f.r, 0, Math.PI * 2);
      ctx.fillStyle = 'rgba(238, 245, 255, ' + a.toFixed(3) + ')';
      ctx.fill();
      if (f.depth > 0.72 && f.r > 2.4) {
        ctx.beginPath();
        ctx.arc(f.x - f.r * 0.25, f.y - f.r * 0.3, f.r * 0.45, 0, Math.PI * 2);
        ctx.fillStyle = 'rgba(255, 255, 255, ' + Math.min(0.95, a + 0.1).toFixed(3) + ')';
        ctx.fill();
      }
    }
    ctx.restore();
  }

  let acc = 0;
  function loop(now) {
    const dtRaw = (now - last) / 1000;
    last = now;
    const dt = Math.min(0.05, Math.max(0, dtRaw)); // 切回标签页时不要跳帧
    frame++;

    if (frame % 12 === 0) rebuildLedges();

    // 固定 1/60 步长，保证不同刷新率下速度一致
    acc += dt;
    let guard = 0;
    while (acc >= 1 / 60 && guard < 4) {
      step(1 / 60);
      acc -= 1 / 60;
      guard++;
    }
    if (guard === 4) acc = 0;

    draw();
    requestAnimationFrame(loop);
  }

  window.addEventListener('pointermove', (e) => {
    mouse.x = e.clientX;
    mouse.y = e.clientY;
    mouse.inside = true;
  }, { passive: true });

  window.addEventListener('pointerleave', () => { mouse.inside = false; });
  window.addEventListener('blur', () => { mouse.inside = false; });
  window.addEventListener('resize', resize, { passive: true });
  window.addEventListener('load', () => { rebuildLedges(); });

  resize();
  // 页面内容随图片加载而变高，重新量一次
  setTimeout(() => { rebuildLedges(); ground.measure(); }, 300);
  setTimeout(() => { rebuildLedges(); }, 1200);

  requestAnimationFrame((t) => { last = t; loop(t); });
})();
