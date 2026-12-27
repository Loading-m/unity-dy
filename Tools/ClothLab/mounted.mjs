// Repeatable solver-only test. No game mesh, renderer, network or window.
import assert from 'node:assert/strict';
import { BoxGeometry, Matrix4, Mesh, Vector3 } from 'three';
import { BackSurfaceField, VerletClothSheet } from './vendor/nb3/src/lib/index.ts';

const fps = 60;
const frames = 8 * fps;
const fixedRows = 2;
const settings = {
  gravity: 0.65, stiffness: 0.62, windStrength: 0.18, windAngleDeg: 14,
  explodeZ: 0, wireframe: false, showCloak: true, showHalo: false, showRibbons: false,
};

// Analytic torso with an armored panel. The panel creates two different depths
// so a flat or unused collision proxy cannot silently pass the contour check.
const torso = new Mesh(new BoxGeometry(.48, 1, .34, 16, 24, 4));
torso.position.y = .89;
const plate = new Mesh(new BoxGeometry(.31, .45, .06, 12, 12, 4));
plate.position.set(0, .06, -.2);
torso.add(plate);
torso.updateMatrixWorld(true);
const field = BackSurfaceField.fromHero(torso, new Matrix4(), 1.85);
assert(Math.abs(field.sampleSpineZ(.95) + .23) < .015, 'plate depth');
assert(Math.abs(field.sampleSpineZ(.55) + .17) < .015, 'torso depth');

function simulate(cols, rows, relative, constraintIterations = 5) {
  const cloth = new VerletClothSheet({
    texture: null, constraintIterations, width: .94, height: 1.12, cols, rows, pinRows: fixedRows,
  });
  const y = 1.32, z = field.sampleSpineZ(y) - .015;
  cloth.conformToBackSurface(field, 0, y, z, .07, .015);
  const mount = new Matrix4().makeTranslation(0, y, z);
  const root = new Matrix4(), anchor = new Matrix4(), inverse = new Matrix4();
  const center = new Vector3(), at = new Vector3(), rest = new Vector3();
  const samples = [];
  let maxPinError = 0, minClearance = Infinity, tested = 0, minHeight = Infinity;
  let largestHemTravel = 0, maxSegmentRatio = 0, worstFrame = -1;
  let x = 0, zPos = 0;
  for (let i = 0; i < frames; i++) {
    const t = i / fps;
    const moving = t >= 1 && t < 6;

    const turn = Math.min(1, Math.max(0, t - 3));
    const angle = Math.PI * .5 * (1 - Math.cos(Math.PI * turn));
    const bob = moving ? .04 * Math.sin(t * Math.PI * 6) : 0;
    // The upstream solver caps world velocity at 3.2 m/s. Compare a world
    // transform to a horizontally rider-relative frame at 5 m/s. The latter
    // preserves turn and saddle motion; steady airflow is from the gust.
    if (moving && !relative) {
      x += Math.sin(angle) * 5 / fps;
      zPos += Math.cos(angle) * 5 / fps;
    }
    root.makeRotationY(angle).setPosition(x, .82 + bob, zPos);
    inverse.copy(root).invert();
    anchor.multiplyMatrices(root, mount);
    center.set(0, .9, 0).applyMatrix4(root);
    const before = performance.now();
    cloth.step(1 / fps, t, anchor, root, center, .19, settings,
      moving ? .65 : 0, .5, 0, field);
    if (i >= fps) samples.push(performance.now() - before);
    for (let p = 0; p < cloth.count; p++) {
      const k = 3 * p;
      at.fromArray(cloth.cur, k);
      assert(Number.isFinite(at.lengthSq()), 'nonfinite particle');
      minHeight = Math.min(minHeight, at.y);
      if (cloth.invMass[p] === 0 || p >= rows * (cols + 1)) {
        rest.fromArray(cloth.localRest, k).applyMatrix4(anchor);
        const travel = at.distanceTo(rest);
        if (cloth.invMass[p] === 0) maxPinError = Math.max(travel, maxPinError);
        else largestHemTravel = Math.max(travel, largestHemTravel);
      }
      if (p >= cols + 1) assert(at.y <= cloth.cur[k + 1 - 3 * (cols + 1)] + .0001, 'inverted row');
      if (!cloth.invMass[p]) continue;
      at.applyMatrix4(inverse);
      const surface = field.sampleColliderZ(at.x, at.y);
      if (surface !== null && Math.abs(at.x) < .13 && at.y >= .45 && at.y <= 1.2) {
        minClearance = Math.min(minClearance, surface - at.z);
        tested++;
      }
    }
    for (const {a,b,rest: len} of cloth.springs) {
      const ratio = at.fromArray(cloth.cur, 3*a).distanceTo(rest.fromArray(cloth.cur, 3*b)) / len;
      assert(Number.isFinite(ratio), 'invalid spring length');
      if (ratio > maxSegmentRatio) { maxSegmentRatio = ratio; worstFrame = i; }
    }
  }
  assert(maxPinError < .00001, 'pins detached');
  assert(minHeight > 0, 'below floor');
  assert(tested > frames && minClearance >= .0069, 'central field clearance');
  assert(largestHemTravel > .05 && largestHemTravel < 2.5, 'static or unstable hem');
  const drop = cloth.cur[1] - cloth.cur[rows * (cols + 1) * 3 + 1];
  assert(drop > .8, 'hem did not settle');
  cloth.dispose();
  samples.sort((a,b) => a-b);
  const q = f => +samples[Math.ceil(samples.length*f)-1].toFixed(4);
  return {constraintIterations, space: relative ? 'carriage' : 'world', cols, rows, worstFrame, particles: cloth.count, tested, minClearanceM: minClearance,
    maxPinErrorM: maxPinError, largestHemTravelM: largestHemTravel, maxSegmentRatio,
    finalDropM: drop, stepMsP50: q(.50), stepMsP95: q(.95)};
}
// Discard one complete pass for JIT warm-up.
simulate(8,10,true);
const cases = [false, true].flatMap(relative => [simulate(8,10,relative), simulate(14,18,relative)]);
cases.push(simulate(14,18,true,12));
for (let j = 0; j < 2; j++) {
  assert(cases[j + 2].maxSegmentRatio < cases[j].maxSegmentRatio, 'rider frame failed to reduce peak stretch');
}
assert(cases[4].maxSegmentRatio < cases[3].maxSegmentRatio, 'additional constraints did not reduce stretch');
console.log(JSON.stringify({upstream: '1f180d58fd48798047f96094b0d8f1277be93fb8', node: process.version, fps, frames, cases}, null, 2));
