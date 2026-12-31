import * as THREE from 'three';
import { mergeGeometries } from './vendor/BufferGeometryUtils.js';

const pink = 0xff599f;
const gold = 0xffda62;
const cream = 0xffefd9;
const ballColors = [0xff7ab7, 0xffd960, 0x8af1fa, 0xb4ed8e, 0xcab2ff, 0xff9e77].map(color => new THREE.Color(color));
const plane = new THREE.PlaneGeometry(1, 1);
const cylinder = new THREE.CylinderGeometry(1, 1, 1, 24);
const cube = new THREE.BoxGeometry(1, 1, 1);
const point = (x, depth) => ({ x, depth });
const xyz = (p, y = 0) => new THREE.Vector3(p.x, y, -p.depth);
const clamp = (x, min, max) => Math.min(max, Math.max(min, x));

export class PinballView {
  constructor(canvas, stage) {
    this.stage = stage;
    this.renderer = new THREE.WebGLRenderer({ canvas, alpha: true, antialias: true, powerPreference: 'high-performance' });
    this.renderer.setClearColor(0x000000, 0);
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 1.22;
    this.world = new THREE.Scene();
    this.camera = new THREE.PerspectiveCamera(36, 1, 12, 160);
    this.offset = new THREE.Vector3(7.4, 54.5, 61.5);
    this.target = new THREE.Vector3(-.12, -.18, -10.21);
    this.focusX = 0;
    this.viewFov = 36;
    this.shake = 0;
    this.zoom = 0;
    this.time = 0;
    this.cache = new Map();
    this.labels = new Map();
    this.limitDpr = 1.5;
    this.world.add(new THREE.HemisphereLight(0xffe2df, 0x522344, 2.15));
    this.addLight(0xffeed4, 2.12, -10, 17, 12);
    this.addLight(0xeb77b0, .83, 9, 10, 5);
    this.addLight(0xffa7cc, 1.4, 1, 14, -15);

    this.art = new THREE.TextureLoader().load(new URL('./assets/playfield-art.png', import.meta.url).href);
    this.art.colorSpace = THREE.SRGBColorSpace;
    this.art.anisotropy = Math.min(8, this.renderer.capabilities.getMaxAnisotropy());
    this.artMaterial = new THREE.MeshBasicMaterial({ map: this.art, toneMapped: false });
    this.shadowTexture = this.makeShadow();
    this.ball = new THREE.Mesh(new THREE.SphereGeometry(.195, 26, 18), this.material(0xebe1eb, .18, .48));
    this.roundMarkers = [];
    this.roundTransform = new THREE.Matrix4();
    this.ballShadow = new THREE.Mesh(plane, new THREE.MeshBasicMaterial({ map: this.shadowTexture, transparent: true, depthWrite: false }));
    this.ballShadow.rotation.x = -Math.PI / 2;
    this.ballShadow.scale.set(.79, .65, 1);
    this.world.add(this.ballShadow, this.ball);
    this.observer = new ResizeObserver(() => this.resize());
    this.observer.observe(stage);
    this.resize();
  }

  addLight(color, intensity, x, y, z) {
    const light = new THREE.DirectionalLight(color, intensity);
    light.position.set(x, y, z);
    this.world.add(light);
  }

  material(color, roughness = .5, metalness = .12, glow = 0) {
    const id = [color, roughness, metalness, glow].join(':');
    if (!this.cache.has(id)) {
      this.cache.set(id, new THREE.MeshStandardMaterial({
        color, roughness, metalness, emissive: glow ? color : 0, emissiveIntensity: glow
      }));
    }
    return this.cache.get(id);
  }

  makeShadow() {
    const canvas = Object.assign(document.createElement('canvas'), { width: 64, height: 64 });
    const ctx = canvas.getContext('2d');
    const gradient = ctx.createRadialGradient(32, 32, 1, 32, 32, 32);
    gradient.addColorStop(0, 'rgba(20,0,10,.60)');
    gradient.addColorStop(.53, 'rgba(20,0,10,.33)');
    gradient.addColorStop(1, 'rgba(20,0,10,0)');
    ctx.fillStyle = gradient;
    ctx.fillRect(0, 0, 64, 64);
    return new THREE.CanvasTexture(canvas);
  }

  put(group, geometry, material, p, height, sx = 1, sy = 1, sz = 1) {
    const mesh = new THREE.Mesh(geometry, material);
    mesh.position.copy(xyz(p, height));
    mesh.scale.set(sx, sy, sz);
    group.add(mesh);
    return mesh;
  }

  bar(group, a, b, width, low, high, material) {
    const dx = b.x - a.x, dz = b.depth - a.depth;
    const length = Math.hypot(dx, dz);
    if (length < .0001) return;
    const mesh = this.put(group, cube, material, point((a.x + b.x) / 2, (a.depth + b.depth) / 2),
      (low + high) / 2, length + width * .36, high - low, width);
    mesh.rotation.y = Math.atan2(dz, dx);
  }

  path(group, points, width, low, high, material) {
    for (let i = 1; i < points.length; i++) this.bar(group, points[i - 1], points[i], width, low, high, material);
  }

  disc(group, p, radius, low, high, material) {
    return this.put(group, cylinder, material, p, (low + high) / 2, radius, high - low, radius);
  }

  ring(group, p, radius, height, material, tube = .028, squash = 1) {
    const name = 'ring:' + radius + ':' + tube;
    if (!this.rings.has(name)) this.rings.set(name, new THREE.TorusGeometry(radius, tube, 7, 36));
    const hoop = this.put(group, this.rings.get(name), material, p, height, 1, squash, 1);
    hoop.rotation.x = -Math.PI / 2;
    return hoop;
  }

  rounded(left, right, front, back, r) {
    const data = [
      [right - r, back - r], [left + r, back - r], [left + r, front + r], [right - r, front + r]
    ];
    const vertices = [];
    for (let corner = 0; corner < 4; corner++) {
      for (let i = 0; i <= 6; i++) {
        const angle = (corner + i / 6) * Math.PI / 2;
        vertices.push(point(data[corner][0] + Math.cos(angle) * r, data[corner][1] + Math.sin(angle) * r));
      }
    }
    return vertices;
  }

  prism(group, vertices, low, high, material, bevel = 0) {
    const shape = new THREE.Shape(vertices.map(p => new THREE.Vector2(p.x, p.depth)));
    const geometry = new THREE.ExtrudeGeometry(shape, {
      depth: high - low, steps: 1, bevelEnabled: bevel > 0, bevelSize: bevel,
      bevelThickness: bevel, bevelSegments: 1, curveSegments: 1
    });
    this.boardGeometries.add(geometry);
    const mesh = this.put(group, geometry, material, point(0, 0), low);
    mesh.rotation.x = -Math.PI / 2;
  }

  build(board) {
    if (this.fixture) {
      this.world.remove(this.fixture);
      for (const geometry of this.boardGeometries) geometry.dispose();
      for (const geometry of this.rings.values()) geometry.dispose();
      for (const label of this.labels.values()) {
        label.map.dispose();
        label.dispose();
      }
      this.labels.clear();
    }
    this.board = board;
    this.boardGeometries = new Set();
    this.rings = new Map();
    this.fixture = new THREE.Group();
    this.fixed = new THREE.Group();
    this.fixture.add(this.fixed);
    this.world.add(this.fixture);
    this.rotors = [];
    this.flashes = [];
    this.holes = [];
    this.wide = board.separator - board.left > 38;
    this.focusX = this.wide ? board.launchX - 12 : 0;
    this.buildCabinet();
    this.buildPlayfield();
    this.buildDevices();
    this.buildPockets();
    this.mergeFixed();
    this.resize();
  }

  buildCabinet() {
    const b = this.board;
    const bands = [
      [-.84, .56, -1.08, -.76, 0x2a0f1b, .045], [-.94, .68, -.86, -.43, 0x4d1732, .045],
      [-.87, .63, -.46, .012, 0x933861, .045], [-.74, .49, -.025, .074, 0xb88042, .045],
      [-.72, .39, .062, .13, 0x582841, .008]
    ];
    for (const [front, edge, low, high, color, bevel] of bands) {
      this.prism(this.fixed, this.rounded(b.left - edge, b.right + edge, front, b.fieldTop + edge, .91),
        low, high, this.material(color, .44, .24), bevel);
    }
    const outside = this.rounded(b.left - .19, b.right + .24, -.51, b.fieldTop + .23, .69);
    const rail = [point(b.right + .24, .27), ...outside.slice(0, outside.findIndex(p => p.depth <= .22))];
    this.path(this.fixed, rail, .215, .13, .67, this.material(0x9d3a66));
    this.path(this.fixed, rail, .117, .66, .737, this.material(0xff4b9e, .39, .24, .49));
    this.bar(this.fixed, point(b.left + .25, -.55), point(b.separator - .06, -.55), .15, .14, .40, this.material(0x7f3154));
    this.bar(this.fixed, point(b.left + .25, -.56), point(b.separator - .06, -.56), .061, .397, .433, this.material(gold, .33, .4, .28));
  }

  buildPlayfield() {
    const b = this.board, top = b.fieldTop - .01;
    const left = b.left + .04, right = b.separator + .10;
    const center = (left + right) / 2;
    const artWidth = Math.min(right - left, (top - .37) * .72);
    this.prism(this.fixed, this.rounded(left, right, .37, top, .37), .129, .145, this.material(0x652645, .78));
    const art = this.put(this.fixed, plane, this.artMaterial, point(center, (top + .37) / 2), .151, artWidth, top - .37, 1);
    art.rotation.x = -Math.PI / 2;

    for (const [side, sign] of [[left, 1], [right, -1]]) {
      const at = side + sign * .55;
      this.bar(this.fixed, point(at, 2.7), point(at, top - .52), .042, .151, .156, this.material(0xad416d, .67, .02, .11));
      for (let depth = 3.05; depth < top - .8; depth += 3.17) {
        this.path(this.fixed, [point(at, depth), point(at + sign * .59, depth + .54), point(at + sign * 1.12, depth + .54)],
          .043, .152, .157, this.material(0xd84a86, .56, .09, .17));
      }
    }

    const runway = [];
    for (let i = 0; i < 55; i++) {
      const depth = .65 + (b.bendEnd - .65) * i / 54;
      const turn = clamp((depth - b.bendStart) / (b.bendEnd - b.bendStart), 0, 1);
      runway.push(point(b.launchX - 2.44 * turn * turn, depth));
    }
    this.path(this.fixed, runway, .81, .144, .16, this.material(0x772e53, .37, .32));
    for (let depth = 1.52; depth < b.bendStart - .39; depth += .66) {
      this.bar(this.fixed, point(b.launchX, depth), point(b.launchX, depth + .23), .043, .158, .169, this.material(gold, .52, .34, .53));
    }
    const lead = b.bendStart - .21;
    const line = [point(b.separator, .39), point(b.separator, lead), point(b.separator - .18, lead + .5), b.gateHinge];
    this.path(this.fixed, line, .236, .15, .64, this.material(0x9b275b));
    this.path(this.fixed, line, .149, .63, .683, this.material(pink, .38, .18, .30));

    this.gate = new THREE.Group();
    this.gate.position.copy(xyz(b.gateHinge, 0));
    const tip = point(b.gateTip.x - b.gateHinge.x, b.gateTip.depth - b.gateHinge.depth);
    this.bar(this.gate, point(0, 0), tip, .16, .30, .63, this.material(0xffd36a, .34, .44, .12));
    this.fixture.add(this.gate);

    const base = this.rounded(b.launchX - .42, b.launchX + .42, -.68, .57, .14);
    this.prism(this.fixed, base, .13, .42, this.material(0x923c64, .54, .2));
    this.plunger = new THREE.Group();
    this.plunger.position.copy(xyz(point(b.launchX, -.49), 0));
    this.bar(this.plunger, point(0, .58), point(0, -.72), .071, .31, .44, this.material(0xd9b8a9, .18, .72));
    this.bar(this.plunger, point(0, -.34), point(0, -.74), .28, .24, .51, this.material(pink, .42, .24));
    this.disc(this.plunger, point(0, -.77), .16, .24, .50, this.material(gold, .36, .39, .20)).rotation.x = Math.PI / 2;
    this.fixture.add(this.plunger);
  }

  buildDevices() {
    const b = this.board;
    b.rails.forEach((path, i) => {
      this.path(this.fixed, path, .255, .15, .48, this.material(i % 2 ? 0xa76137 : 0x932c61));
      this.path(this.fixed, path, .19, .465, .535, this.material(i % 2 ? gold : pink, .38, .34, .20));
      path.forEach(p => this.disc(this.fixed, p, .095, .18, .535, this.material(i % 2 ? gold : pink, .40, .3, .20)));
    });
    b.bumpers.forEach((peg, i) => {
      const p = peg.center, height = peg.isPost ? .49 : .60;
      const color = peg.isPost ? 0xff9cc5 : i % 2 ? gold : pink;
      this.disc(this.fixed, p, peg.radius + .045, .15, .23, this.material(0x52243c));
      this.disc(this.fixed, p, peg.radius, .225, height - .062, this.material(color, .4, .18));
      const lit = this.disc(this.fixture, p, peg.radius * .86, height - .062, height,
        this.material(color, .38, .25, .34).clone());
      this.flashes.push(lit);
      if (!peg.isPost) {
        const d = .14;
        this.bar(this.fixed, point(p.x - d, p.depth), point(p.x + d, p.depth), .044, height, height + .017, this.material(cream, .4, .1, .37));
        this.bar(this.fixed, point(p.x, p.depth - d), point(p.x, p.depth + d), .044, height, height + .017, this.material(cream, .4, .1, .37));
      }
    });
    this.portal(this.fixed, b.sidePortal, .53, pink);
    this.portal(this.fixed, b.sidePortalExit, .53, gold);
    b.boostPads.forEach((p, i) => this.pad(p, b.boostAims[i], 3));
    b.magnets.forEach((p, i) => this.pad(p, point(b.magnetPolarity[i], 0), 1));
    b.slingshots.forEach(triangle => {
      this.prism(this.fixed, triangle, .15, .445, this.material(gold, .37, .29), .02);
      this.path(this.fixed, [...triangle, triangle[0]], .067, .429, .48, this.material(pink, .36, .28, .27));
    });
    b.rotors.forEach(p => {
      this.disc(this.fixed, p, .32, .15, .31, this.material(0x632444));
      this.ring(this.fixed, p, .96, .152, this.material(0xd75d9a), .018);
      const rotor = new THREE.Group();
      rotor.position.copy(xyz(p));
      this.bar(rotor, point(-.78, 0), point(.78, 0), .20, .23, .49, this.material(0x9f2f61));
      this.bar(rotor, point(-.78, 0), point(0, 0), .14, .47, .54, this.material(pink, .36, .18, .39));
      this.bar(rotor, point(0, 0), point(.78, 0), .14, .47, .54, this.material(gold, .36, .18, .39));
      this.disc(rotor, point(0, 0), .18, .26, .62, this.material(gold, .32, .24, .27));
      this.fixture.add(rotor);
      this.rotors.push(rotor);
    });
  }

  portal(group, p, radius, color) {
    this.disc(group, p, radius * .91, .155, .175, this.material(0x270c29));
    const light = this.material(color, .39, .22, .65);
    this.ring(group, p, radius * 1.04, .239, light, .055);
    this.ring(group, p, radius * .73, .19, light, .019);
    for (let arm = 0; arm < 2; arm++) {
      const spiral = [];
      for (let step = 0; step < 13; step++) {
        const amount = step / 12, angle = arm * Math.PI + amount * 2.02;
        const r = radius * (.16 + amount * .56);
        spiral.push(point(p.x + Math.cos(angle) * r, p.depth + Math.sin(angle) * r));
      }
      this.path(group, spiral, .029, .181, .198, light);
    }
  }

  pad(p, aim, arrows) {
    const light = this.material(arrows > 1 ? gold : pink, .40, .2, .57);
    this.disc(this.fixed, p, .57, .151, .176, this.material(0x622440));
    this.ring(this.fixed, p, .51, .181, light, .027);
    for (let i = 0; i < arrows; i++) {
      const offset = (i - (arrows - 1) / 2) * .205;
      const c = point(p.x + aim.x * offset, p.depth + aim.depth * offset);
      this.path(this.fixed, [
        point(c.x - aim.depth * .23, c.depth + aim.x * .23), point(c.x + aim.x * .15, c.depth + aim.depth * .15),
        point(c.x + aim.depth * .23, c.depth - aim.x * .23)
      ], .05, .176, .199, light);
    }
  }

  buildPockets() {
    const b = this.board;
    b.cups.forEach((p, i) => {
      const group = new THREE.Group();
      group.position.copy(xyz(p));
      const center = point(0, 0);
      this.disc(group, center, .51, .151, .177, this.material(0x20091e));
      this.ring(group, center, .55, .23, this.material(gold, .35, .42, .25), .044, .87);
      if (i > 0) {
        const edge = -b.lanePitch * .5;
        this.bar(group, point(edge, -.35), point(edge, 1.95), .135, .15, .39, this.material(0xae456b));
        this.bar(group, point(edge, -.35), point(edge, 1.95), .08, .378, .415, this.material(gold, .38, .24, .42));
      }

      const cap = new THREE.Group();
      this.disc(cap, center, .51, .174, .248, this.material(0x58243e, .42, .32));
      const ink = this.material(0xf08aaf, .37, .18, .42);
      this.bar(cap, point(-.24, -.19), point(.24, .19), .053, .247, .267, ink);
      this.bar(cap, point(-.24, .19), point(.24, -.19), .053, .247, .267, ink);
      group.add(cap);
      const mouth = new THREE.Group();
      this.portal(mouth, point(0, b.returnMouths[i].depth - p.depth), .72, 0xf06bbe);
      group.add(mouth);
      const badge = this.put(group, plane, this.label(b.numbers[i]), point(0, -.77), .35, .96, .49, 1);
      this.fixture.add(group);
      this.holes.push({ number: b.numbers[i], group, cap, mouth, badge });
    });
  }

  label(number) {
    const canvas = Object.assign(document.createElement('canvas'), { width: 128, height: 72 });
    const ctx = canvas.getContext('2d');
    ctx.fillStyle = '#45243a';
    ctx.fillRect(0, 0, 128, 72);
    ctx.strokeStyle = '#efbc69';
    ctx.lineWidth = 6;
    ctx.strokeRect(4, 4, 120, 64);
    ctx.fillStyle = '#fff0af';
    ctx.font = 'bold 50px Gungsuh, 궁서, Batang, serif';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(String(number), 64, 38, 114);
    const map = new THREE.CanvasTexture(canvas);
    map.colorSpace = THREE.SRGBColorSpace;
    const material = new THREE.MeshBasicMaterial({ map, toneMapped: false });
    this.labels.set(number, material);
    return material;
  }

  markPockets(drawn, eligible) {
    const closed = new Set(drawn), open = new Set(eligible);
    for (const hole of this.holes) {
      hole.cap.visible = closed.has(hole.number);
      hole.mouth.visible = !open.has(hole.number);
      hole.badge.material.color.set(open.has(hole.number) ? 0xffffff : 0xbab0ba);
    }
  }

  mergeFixed() {
    this.fixed.updateMatrixWorld(true);
    const batches = new Map();
    for (const mesh of this.fixed.children) {
      const copy = mesh.geometry.index ? mesh.geometry.toNonIndexed() : mesh.geometry.clone();
      copy.applyMatrix4(mesh.matrixWorld);
      const list = batches.get(mesh.material) ?? [];
      list.push(copy);
      batches.set(mesh.material, list);
    }
    this.fixed.clear();
    for (const [material, list] of batches) {
      const geometry = mergeGeometries(list);
      this.boardGeometries.add(geometry);
      this.fixed.add(new THREE.Mesh(geometry, material));
      list.forEach(value => value.dispose());
    }
  }

  resize() {
    const w = Math.max(1, this.stage.clientWidth), h = Math.max(1, this.stage.clientHeight);
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, this.limitDpr));
    this.renderer.setSize(w, h, false);
    this.camera.aspect = w / h;
    this.viewFov = this.board ? this.fitFov() : 36;
    this.camera.fov = this.viewFov;
    this.camera.updateProjectionMatrix();
  }

  fitFov() {
    const b = this.board;
    if (this.wide) {
      const width = Math.max(41, 17.25 * this.camera.aspect);
      return THREE.MathUtils.radToDeg(2 * Math.atan(width / (2 * this.offset.length() * this.camera.aspect)));
    }
    const forward = this.offset.clone().negate().normalize();
    const right = new THREE.Vector3().crossVectors(forward, new THREE.Vector3(0, 1, 0)).normalize();
    const up = new THREE.Vector3().crossVectors(right, forward);
    const eye = this.target.clone().add(this.offset);
    let tangent = 0;
    for (const x of [b.left - .78, b.right + .76]) {
      for (const z of [1.10, -b.fieldTop - .77]) {
        for (const y of [-1.21, .83]) {
          const v = new THREE.Vector3(x, y, z).sub(eye), distance = v.dot(forward);
          tangent = Math.max(tangent, Math.abs(v.dot(right) / distance) / this.camera.aspect, Math.abs(v.dot(up) / distance));
        }
      }
    }
    return THREE.MathUtils.radToDeg(2 * Math.atan(tangent * 1.045));
  }

  renderRound(balls) {
    this.roundMarkers.length = 0;
    if (!balls?.length) {
      if (this.roundMesh) this.roundMesh.count = 0;
      return;
    }
    if (!this.roundMesh || this.roundMesh.instanceMatrix.count < balls.length) {
      if (this.roundMesh) {
        this.world.remove(this.roundMesh);
        this.roundMesh.dispose();
        this.roundMesh.geometry.dispose();
      }
      this.roundMesh = new THREE.InstancedMesh(new THREE.SphereGeometry(.195, 16, 12), this.material(0xffffff, .27, .22), balls.length);
      this.roundMesh.frustumCulled = false;
      this.roundMesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
      this.world.add(this.roundMesh);
    }
    const mesh = this.roundMesh;
    mesh.count = balls.length;
    balls.forEach(({ player, slot, position, height, onRail }, index) => {
      if (onRail) {
        const space = clamp((this.board.gateHinge.depth - position.depth) / 2.8, 0, 1);
        position = point(position.x, position.depth + (slot % 12) * .53 * space);
      }
      const tint = ballColors[(player - 1) % ballColors.length];
      mesh.setMatrixAt(index, this.roundTransform.makeTranslation(position.x, height, -position.depth));
      mesh.setColorAt(index, tint);
      this.roundMarkers.push({ position, height, player, color: '#' + tint.getHexString() });
    });
    mesh.instanceMatrix.needsUpdate = true;
    mesh.instanceColor.needsUpdate = true;
  }

  render(frame, displayedPower, ballVisible, dt) {
    if (!this.board) return;
    this.time += dt;
    const b = this.board;
    this.ball.visible = this.ballShadow.visible = ballVisible && !frame.round;
    this.renderRound(frame.round?.balls);
    this.ball.position.copy(xyz(frame.position, frame.height));
    this.ballShadow.position.copy(xyz(frame.position, .168));
    if (frame.direction && frame.speed > .08) {
      const axis = new THREE.Vector3(frame.direction.depth, 0, frame.direction.x).normalize();
      if (axis.lengthSq() > 0) this.ball.rotateOnWorldAxis(axis, frame.spin * dt);
    }
    this.gate.rotation.y = -frame.gate * 1.08;
    this.plunger.position.z = .49 + Math.max(displayedPower, frame.recoil) * 1.32;
    this.rotors.forEach((rotor, index) => { rotor.rotation.y = frame.rotors[index] || 0; });

    for (const event of frame.impacts) {
      this.shake = Math.min(.9, Math.max(this.shake, event.impulse / 26));
      const mesh = this.flashes[event.bumper];
      if (mesh) {
        mesh.userData.pulse = .27;
        this.activeFlashes ??= new Set();
        this.activeFlashes.add(mesh);
      }
    }
    if (this.activeFlashes) {
      for (const mesh of this.activeFlashes) {
        mesh.userData.pulse -= dt;
        mesh.material.emissiveIntensity = .34 + Math.max(0, mesh.userData.pulse) * 3.1;
        if (mesh.userData.pulse <= 0) this.activeFlashes.delete(mesh);
      }
    }

    const goalX = this.wide ? clamp(frame.position.x, b.left + 14, b.right - 14) : 0;
    this.focusX += (goalX - this.focusX) * (1 - Math.exp(-9.4 * dt));
    if (this.wide) {
      for (const hole of this.holes) hole.group.visible = Math.abs(hole.group.position.x - this.focusX) < 36;
    }
    this.zoom += (clamp((frame.speed - 7.5) / 23, 0, 1) * .74 - this.zoom) * (1 - Math.exp(-7.4 * dt));
    this.shake *= Math.exp(-11.5 * dt);
    const jitterX = Math.sin(this.time * 88) * this.shake * .045;
    const jitterY = Math.cos(this.time * 112) * this.shake * .035;
    this.camera.position.copy(this.target).add(this.offset);
    this.camera.position.x += this.focusX + jitterX;
    this.camera.position.y += jitterY;
    this.camera.lookAt(this.target.x + this.focusX + 1.4 * jitterX, this.target.y + 1.4 * jitterY, this.target.z);
    this.camera.fov = this.viewFov + this.zoom;
    this.camera.updateProjectionMatrix();
    this.renderer.render(this.world, this.camera);
  }

  project(p, height = .32) {
    const v = xyz(p, height).project(this.camera);
    return { x: (v.x * .5 + .5) * this.stage.clientWidth, y: (-v.y * .5 + .5) * this.stage.clientHeight };
  }
}
