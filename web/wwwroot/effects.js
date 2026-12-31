const colors = ['#ff73bb', '#ffe183', '#fff2dc'];
const orbitColors = ['#ff91c7', '#ffcf8e', '#d1a7ff'];

export class Effects {
  constructor(canvas) {
    this.canvas = canvas;
    this.ctx = canvas.getContext('2d');
    this.sparks = [];
    this.dust = Array.from({ length: 14 }, () => [Math.random(), Math.random(), .7 + Math.random() * 1.1, .011 + Math.random() * .02]);
    this.time = 0;
    this.reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
  }

  hit(view, impact) {
    if (impact.impulse < 1.8) return;
    const portal = ['PortalIn', 'PortalOut', 'ReturnPortal'].includes(impact.kind);
    if (portal) {
      if (!this.reduced) this.tidalSparks(view, impact);
      return;
    }
    const p = view.project(impact.position);
    const next = view.project({
      x: impact.position.x + impact.normal.x,
      depth: impact.position.depth + impact.normal.depth
    });
    const angle = Math.atan2(next.y - p.y, next.x - p.x);
    const strength = Math.min(1, impact.impulse / 26);
    const hue = ['Bumper', 'Spring'].includes(impact.kind) ? 0 : 1;
    const count = (this.reduced ? 3 : 6) + Math.round(strength * 6);
    this.burst(p, angle, 2.0, count, strength, hue);
    if (!this.reduced) {
      this.sparks.push({ x: p.x, y: p.y, vx: 0, vy: 0, life: .28, maxLife: .28, size: 9 + strength * 14,
        hue, ring: true });
    }
  }

  tidalSparks(view, impact) {
    const center = view.project(impact.position, .72);
    const edge = view.project({ x: impact.position.x + 1, depth: impact.position.depth }, .72);
    const unit = Math.hypot(edge.x - center.x, edge.y - center.y);
    const outward = impact.kind === 'PortalOut';
    for (let i = 0; i < 15; i++) {
      const life = .34 + Math.random() * .33;
      this.sparks.push({ x: center.x, y: center.y, life, maxLife: life, size: unit * (.93 + Math.random() * .98),
        angle: i * 2.39996, outward, tint: orbitColors[i % orbitColors.length], orbit: true });
    }
    if (this.sparks.length > 220) this.sparks.splice(0, this.sparks.length - 220);
  }

  burst(p, angle, spread, count, strength, hue) {
    for (let i = 0; i < count; i++) {
      const turn = angle + (Math.random() - .5) * spread;
      const speed = (34 + strength * 205) * (.4 + Math.random() * .68);
      const life = .17 + Math.random() * .28;
      this.sparks.push({ x: p.x, y: p.y, vx: Math.cos(turn) * speed, vy: Math.sin(turn) * speed - 31,
        life, maxLife: life, size: 1 + strength * 2, hue });
    }
    if (this.sparks.length > 220) this.sparks.splice(0, this.sparks.length - 220);
  }

  celebrate() {
    if (this.reduced) return;
    const w = this.canvas.clientWidth, h = this.canvas.clientHeight;
    for (let i = 0; i < 55; i++) {
      const left = i % 2 === 0, life = 1.0 + Math.random() * .88;
      this.sparks.push({ x: w * (left ? .15 : .85), y: h * .58, vx: (left ? 1 : -1) * (40 + Math.random() * 170),
        vy: -123 - Math.random() * 219, size: 3 + Math.random() * 5, life, maxLife: life, hue: i % colors.length, confetti: true });
    }
  }

  render(dt) {
    const w = this.canvas.clientWidth, h = this.canvas.clientHeight;
    const scale = Math.min(1.5, devicePixelRatio);
    const cw = Math.floor(w * scale), ch = Math.floor(h * scale);
    if (this.canvas.width !== cw || this.canvas.height !== ch) {
      this.canvas.width = cw;
      this.canvas.height = ch;
    }
    const ctx = this.ctx;
    ctx.setTransform(scale, 0, 0, scale, 0, 0);
    ctx.clearRect(0, 0, w, h);
    this.time += dt;
    if (!this.reduced) {
      ctx.fillStyle = '#ffe1ed';
      for (const [x, y, r, speed] of this.dust) {
        ctx.globalAlpha = .23 + .12 * Math.sin(this.time + x * 11);
        ctx.beginPath();
        ctx.arc(x * w, ((y + this.time * speed) % 1) * h, r, 0, Math.PI * 2);
        ctx.fill();
      }
    }
    for (let i = this.sparks.length - 1; i >= 0; i--) {
      const p = this.sparks[i];
      p.life -= dt;
      if (p.life <= 0) { this.sparks.splice(i, 1); continue; }
      const fade = p.life / p.maxLife;
      ctx.globalAlpha = Math.min(1, fade * 1.9);
      if (p.orbit) {
        const flight = 1 - fade;
        const direction = p.outward ? -1 : 1;
        ctx.strokeStyle = p.tint;
        ctx.lineWidth = 1.15;
        ctx.beginPath();
        for (let step = 0; step < 4; step++) {
          const travel = Math.max(0, flight - step * .035);
          const radius = p.size * (.15 + .85 * (p.outward ? travel : 1 - travel));
          const angle = p.angle + direction * travel * (2.9 + travel * 2.2);
          const x = p.x + Math.cos(angle) * radius;
          const y = p.y + (Math.sin(angle) * .48 + Math.cos(angle) * .16) * radius;
          if (step === 0) ctx.moveTo(x, y);
          else ctx.lineTo(x, y);
        }
        ctx.stroke();
        continue;
      }
      ctx.fillStyle = ctx.strokeStyle = colors[p.hue];
      if (p.ring) {
        ctx.beginPath();
        ctx.lineWidth = 1.1;
        ctx.arc(p.x, p.y, p.size * (1 - fade) + 2, 0, Math.PI * 2);
        ctx.stroke();
        continue;
      }
      p.x += p.vx * dt;
      p.y += p.vy * dt;
      p.vy += 249 * dt;
      if (p.confetti) {
        ctx.save();
        ctx.translate(p.x, p.y);
        ctx.rotate(p.life * 8 + i);
        ctx.fillRect(-p.size * .5, -p.size, p.size, p.size * 1.6);
        ctx.restore();
      } else {
        ctx.lineWidth = p.size;
        ctx.beginPath();
        ctx.moveTo(p.x, p.y);
        ctx.lineTo(p.x - p.vx * .028 * fade, p.y - p.vy * .028 * fade);
        ctx.stroke();
      }
    }
    ctx.globalAlpha = 1;
  }

  labelBalls(view) {
    const ctx = this.ctx;
    const width = this.canvas.clientWidth, height = this.canvas.clientHeight;
    const occupied = new Set();
    ctx.font = 'bold 11px sans-serif';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    for (const marker of view.roundMarkers) {
      const p = view.project(marker.position, marker.height + .35);
      if (p.x < 14 || p.x > width - 14 || p.y < 12 || p.y > height - 12) continue;
      const cell = Math.round(p.x / 19) + ':' + Math.round(p.y / 13);
      if (occupied.has(cell)) continue;
      occupied.add(cell);
      ctx.lineWidth = 3;
      ctx.strokeStyle = '#2b1123';
      ctx.fillStyle = marker.color;
      ctx.strokeText(marker.player, p.x, p.y);
      ctx.fillText(marker.player, p.x, p.y);
    }
  }
}

export class Impacts {
  constructor() { this.enabled = true; this.context = null; this.last = 0; }
  unlock() {
    if (!this.enabled) return;
    const Audio = window.AudioContext || window.webkitAudioContext;
    if (!Audio) return;
    try {
      this.context ??= new Audio();
      if (this.context.state === 'suspended') void this.context.resume().catch(() => {});
    } catch { /* Missing audio output never interrupts a draw. */ }
  }
  play(impact) {
    const context = this.context;
    if (!this.enabled || !context || context.state !== 'running' || impact.impulse < 1.6) return;
    const now = context.currentTime;
    if (now < this.last + .037) return;
    this.last = now;
    const warp = ['PortalIn', 'PortalOut', 'ReturnPortal'].includes(impact.kind);
    const kick = ['Magnet', 'Booster', 'Unstick'].includes(impact.kind);
    const click = ['Gate', 'Post', 'Spinner'].includes(impact.kind);
    const length = warp ? .20 : kick ? .12 : .073;
    const sound = context.createBuffer(1, Math.ceil(context.sampleRate * length), context.sampleRate);
    const samples = sound.getChannelData(0);
    const frequency = click ? 1180 : warp ? 520 : kick ? 405 : impact.kind === 'Bumper' ? 365 : 190;
    const gain = Math.min(.22, .023 + impact.impulse * .006);
    for (let i = 0; i < samples.length; i++) {
      const t = i / context.sampleRate;
      const wave = Math.sin(Math.PI * 2 * frequency * (t + (kick ? 4 : -3.1) * t * t));
      const envelope = Math.min(1, 1600 * t) * Math.exp(-t * (warp || kick ? 26 : 72));
      samples[i] = gain * envelope * (.60 * wave + (Math.random() * 2 - 1) * (click ? .52 : .32));
    }
    const source = context.createBufferSource();
    source.buffer = sound;
    source.connect(context.destination);
    source.start(now);
  }
}
