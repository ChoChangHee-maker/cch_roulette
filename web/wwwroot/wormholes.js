import * as THREE from 'three';

const styles = {
  entrance: { hot: 0xffbc68, cold: 0xff3b95, tilt: -.16, spin: 1 },
  exit: { hot: 0xffedb0, cold: 0xb172ff, tilt: .14, spin: -1 },
  return: { hot: 0xff9fc9, cold: 0x9b58ff, tilt: -.11, spin: 1 }
};
const halfHeight = .73;
const geometry = new THREE.PlaneGeometry(1, halfHeight);
const lifetime = .9;

const vertexShader = /* glsl */`
varying vec2 uvPoint;
void main() {
  uvPoint = uv;
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}`;

const fragmentShader = /* glsl */`
varying vec2 uvPoint;
uniform vec3 hot, cold;
uniform float time, tilt, spin, seed, pulse, fade;

float band(float d, float width) {
  float x = d / width;
  return exp(-x * x);
}

float filament(float r, float angle, float t) {
  float waves = sin(angle * 3.0 + r * 13.0 - t * 2.2);
  float ridges = .5 + .5 * cos(62.0 * r + 7.0 * waves - 2.5 * cos(angle * 7.0 - t));
  float wisps = .5 + .5 * sin(128.0 * r + angle * 10.0 + waves * 3.0 + t * 4.0);
  return .32 + .47 * ridges + .21 * wisps;
}

float hash(float n) { return fract(sin(n * 127.1) * 43758.54); }

float motes(vec2 p, float t) {
  vec2 ellipse = p * vec2(1.0, 2.05);
  float r = length(ellipse);
  float sector = (atan(ellipse.y, ellipse.x + 1e-5) + 3.141593) * 7.0;
  sector += t * 2.7 + r * 15.0;
  float cell = floor(sector);
  float speck = band(fract(sector) - .5, .14);
  float orbit = .44 + .54 * hash(mod(cell, 44.0) + seed);
  return speck * band(r - orbit, .010) * (.25 + .75 * hash(cell + 3.0));
}

void main() {
  vec2 p = (uvPoint * 2.0 - 1.0) * vec2(1.0, .73);
  float edge = (1.0 - smoothstep(.87, 1.0, abs(p.x))) * (1.0 - smoothstep(.60, .73, abs(p.y)));
  if (edge < .001) discard;
  float s = sin(tilt), c = cos(tilt);
  vec2 q = mat2(c, -s, s, c) * p;
  float t = time * spin + seed;
  float r = length(p);
  float horizon = .305 + pulse * .012;
  float aa = max(fwidth(r) * .8, .005);
  float silhouette = 1.0 - smoothstep(horizon - aa, horizon + aa, r);
  float brightSide = .56 + .44 * (1.0 - smoothstep(-.62, .65, q.x * spin));

  // The back of the accretion disk bends around the event horizon into two visible arcs.
  float arcX = q.x / .78;
  float arch = sqrt(max(0.004, 1.0 - arcX * arcX));
  float arcEdge = 1.0 - smoothstep(.84, 1.10, abs(arcX));
  float upper = q.y - (.016 + .435 * arch);
  float lower = q.y + (.068 + .285 * arch);
  float arcs = (band(upper, .051) * .77 + band(lower, .041) * .40) * arcEdge;
  float threads = (band(upper - .020, .009) * .77 + band(upper + .026, .013) * .40
    + band(lower + .013, .010) * .52) * arcEdge;
  float curl = filament(r + .18 * q.y, atan(q.y, q.x + 1e-5), t);
  arcs *= (.40 + .60 * curl) * (1.0 - silhouette);
  threads *= (.55 + .45 * curl) * (1.0 - silhouette);

  // The nearer stream passes in front of the shadow. Its compressed texture gives the disk depth.
  float bow = .115 * exp(-5.5 * q.x * q.x);
  vec2 disk = vec2(q.x, (q.y + bow) * 3.85);
  float dr = length(disk);
  float da = atan(disk.y, disk.x + 1e-5);
  float front = 1.0 - smoothstep(-.025, .008, disk.y);
  float ringMask = smoothstep(.25, .43, dr) * (1.0 - smoothstep(.68, 1.0, dr));
  float bands = filament(dr, da, t);
  float flow = ringMask * bands * (1.0 - silhouette * (1.0 - front));
  float ridge = band(q.y + bow + .053, .016) * smoothstep(.08, .34, abs(q.x))
    * (1.0 - smoothstep(.60, .93, abs(q.x))) * (.52 + .48 * bands);

  float photon = band(r - horizon - .012, .009 + aa * .52) * (.79 + .21 * sin(atan(q.y, q.x + 1e-5) * 2.0 + .45));
  float outerHalo = band(r - horizon - .050, .085) * (1.0 - silhouette);
  float wake = band(q.y + bow, .098) * (1.0 - smoothstep(.53, 1.0, abs(q.x))) * (1.0 - silhouette);
  float wave = pulse * band(r - (.36 + (1.0 - pulse) * .41), .032) * (1.0 - silhouette);
  float dust = motes(q, t) * (.40 + .55 * pulse) * (1.0 - silhouette);

  vec3 light = cold * (outerHalo * .30 + wake * .28 + arcs * 1.42 + wave * 1.3);
  light += mix(cold, hot, .72) * (flow * 2.3 + threads * 1.04) * brightSide;
  light += hot * (ridge * 1.58 + arcs * .48 + photon * 1.34 + dust * 2.05);
  light += vec3(1.0, .76, .66) * (photon * .75 + threads * .48 + dust * .80) * brightSide;
  light *= 1.0 + pulse * .62;
  float glow = max(light.r, max(light.g, light.b));
  float opacity = silhouette + (1.0 - silhouette) * (1.0 - exp(-glow * 2.7));
  vec3 color = 1.0 - exp(-light * 1.23 / max(.28, opacity));
  gl_FragColor = vec4(color, opacity * edge * fade);
  #include <colorspace_fragment>
}`;

export class Wormholes {
  constructor(world) {
    this.world = world;
    this.reduced = matchMedia('(prefers-reduced-motion: reduce)');
    this.placed = [];
    this.transient = [];
    this.material = new THREE.ShaderMaterial({
      uniforms: {
        hot: { value: new THREE.Color() }, cold: { value: new THREE.Color() },
        time: { value: 0 }, tilt: { value: 0 }, spin: { value: 1 }, seed: { value: 0 },
        pulse: { value: 0 }, fade: { value: 1 }
      },
      vertexShader, fragmentShader, transparent: true, depthWrite: false, toneMapped: false
    });
    this.palette = Object.fromEntries(Object.entries(styles).map(([kind, style]) => [kind, {
      ...style, hot: new THREE.Color(style.hot), cold: new THREE.Color(style.cold)
    }]));
  }

  make(parent) {
    const mesh = new THREE.Mesh(geometry, this.material);
    const portal = { mesh, activated: -lifetime, width: 0, fade: 1 };
    mesh.onBeforeRender = () => {
      const u = this.material.uniforms;
      const style = this.palette[portal.kind];
      u.hot.value.copy(style.hot);
      u.cold.value.copy(style.cold);
      u.tilt.value = style.tilt;
      u.spin.value = style.spin;
      u.seed.value = portal.seed;
      u.pulse.value = portal.pulse;
      u.fade.value = portal.fade;
      this.material.uniformsNeedUpdate = true;
    };
    parent.add(mesh);
    return portal;
  }

  position(portal, p, kind, width) {
    portal.point = p;
    portal.kind = kind;
    portal.width = width;
    portal.seed = ((p.x * .643 + p.depth * .387) % 7 + 7) % 7;
    portal.mesh.position.set(p.x, .17 + width * .19, -p.depth);
  }

  add(parent, p, kind, width) {
    const portal = this.make(parent);
    this.position(portal, p, kind, width);
    this.placed.push(portal);
    return portal.mesh;
  }

  reset() {
    this.placed.length = 0;
    for (const portal of this.transient) portal.mesh.visible = false;
  }

  react(impact, now) {
    const { kind, position } = impact;
    if (kind !== 'PortalIn' && kind !== 'PortalOut' && kind !== 'ReturnPortal') return;
    const placed = this.placed.find(portal => portal.mesh.visible
      && Math.hypot(portal.point.x - position.x, portal.point.depth - position.depth) < .62);
    if (placed) {
      placed.activated = now;
      return;
    }

    let portal = this.transient.find(item => !item.mesh.visible || now - item.activated >= lifetime);
    if (!portal) {
      if (this.transient.length < 6) {
        portal = this.make(this.world);
        this.transient.push(portal);
      } else {
        portal = this.transient.reduce((oldest, item) => item.activated < oldest.activated ? item : oldest);
      }
    }
    this.position(portal, position, kind === 'PortalOut' ? 'exit' : 'return', kind === 'PortalOut' ? 2.75 : 2.5);
    portal.activated = now;
    portal.mesh.visible = true;
  }

  update(camera, now) {
    const motion = !this.reduced.matches;
    this.material.uniforms.time.value = motion ? now : 0;
    const orient = portal => {
      if (!portal.mesh.visible) return;
      const age = now - portal.activated;
      portal.pulse = Math.max(0, 1 - age / lifetime) * (motion ? 1 : .25);
      portal.mesh.quaternion.copy(camera.quaternion);
      portal.mesh.scale.setScalar(portal.width * (1 + .13 * portal.pulse));
    };
    for (const portal of this.placed) orient(portal);
    for (const portal of this.transient) {
      const age = now - portal.activated;
      if (age >= lifetime) portal.mesh.visible = false;
      portal.fade = Math.max(0, 1 - age / lifetime) * Math.min(1, .4 + age * 15);
      orient(portal);
    }
  }
}
