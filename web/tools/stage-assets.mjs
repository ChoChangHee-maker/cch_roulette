import { copyFile, mkdir } from 'node:fs/promises';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const web = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const target = resolve(web, 'wwwroot');
const three = resolve(web, 'node_modules', 'three');

await Promise.all(['assets', 'vendor'].map(dir => mkdir(resolve(target, dir), { recursive: true })));
await Promise.all([
  copyFile(resolve(web, '../src/PlayfieldArtwork.png'), resolve(target, 'assets/playfield-art.png')),
  copyFile(resolve(web, '../src/GiftPinball.ico'), resolve(target, 'assets/pinball.ico')),
  copyFile(resolve(three, 'build/three.module.min.js'), resolve(target, 'vendor/three.module.min.js')),
  copyFile(resolve(three, 'build/three.core.min.js'), resolve(target, 'vendor/three.core.min.js')),
  copyFile(resolve(three, 'examples/jsm/utils/BufferGeometryUtils.js'), resolve(target, 'vendor/BufferGeometryUtils.js')),
  copyFile(resolve(three, 'LICENSE'), resolve(target, 'vendor/three-LICENSE.txt')),
]);
