import { BATTLE_DISPLAY } from './simulation.mjs';
import { MISSIONS } from './missions.mjs';
import { makeScenery, kinds, TILE, COLS } from './dover-scenery.mjs';
import * as missileArt from './missile-art.js';
import { clamp, lerp } from './flight-model.mjs';

const TAU = 2 * Math.PI;
// The native renderer consumes the contour vertices. No browser paths are rasterized here.
globalThis.Path2D = class { moveTo() {} lineTo() {} closePath() {} addPath() {} };
let scene;

function decode(text) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
  const code = new Int16Array(128);
  for (let i = 0; i < alphabet.length; i++) code[alphabet.charCodeAt(i)] = i;
  const size = text.length * 3 / 4 - (text.endsWith('==') ? 2 : text.endsWith('=') ? 1 : 0);
  const result = new Uint8Array(size);
  for (let i = 0, j = 0; j < size; i += 4, j += 3) {
    const word = code[text.charCodeAt(i)] << 18 | code[text.charCodeAt(i + 1)] << 12 |
      code[text.charCodeAt(i + 2)] << 6 | code[text.charCodeAt(i + 3)];
    result[j] = word >> 16;
    result[j + 1] = word >> 8;
    result[j + 2] = word;
  }
  return result;
}

function loadDover(map, survey, cover) {
  const terrain = decode(survey), landCover = decode(cover);
  const { airfields, runway, worldUnitsPerKilometer, map: { bounds } } = BATTLE_DISPLAY;
  const { minX, minZ, maxX, maxZ } = bounds;
  function cell(x, z, size) {
    const col = clamp(Math.floor((x - minX) / (maxX - minX) * size), 0, size - 1);
    const row = clamp(Math.floor((z - minZ) / (maxZ - minZ) * size), 0, size - 1);
    return row * size + col;
  }
  const surveySize = Math.sqrt(terrain.length / 2), coverSize = Math.sqrt(landCover.length);
  const sampleShore = (x, z) => (terrain[cell(x, z, surveySize) * 2 + 1] - 127.5) * 4;
  const isWoodland = (x, z) => landCover[cell(x, z, coverSize)] === 10;
  const unitsPerMeter = worldUnitsPerKilometer / 1000;
  const atlasWidth = TILE * COLS, atlasHeight = TILE * Math.ceil(kinds.length / COLS);
  const regions = new Map(kinds.map((kind, i) => {
    const x = (i % COLS) * TILE, z = Math.floor(i / COLS) * TILE;
    return [kind, [(x + .5) / atlasWidth, (z + .5) / atlasHeight,
      (x + TILE - .5) / atlasWidth, (z + TILE - .5) / atlasHeight]];
  }));
  const factory = Object.values(MISSIONS).find(mission => mission.factory)?.factory;
  scene = packer(makeScenery(JSON.parse(map), sampleShore, unitsPerMeter, airfields, runway,
    factory, isWoodland), regions, unitsPerMeter);
}

let aircraft;
function jets() {
  return aircraft ??= JET_MODELS.map(model => {
    const mesh = model.pods ? buildBomberMesh(model) : buildJetMesh(model);
    return { ...mesh, span: model.wing.at(-1)[0], pivot: model.wingPivot, brake: model.speedBrake?.[0] };
  });
}

globalThis.tosArt = {
  loadDover,
  scenery: (x, z, width, height, time) => scene({ x, z }, width, height, time),
  models: () => JSON.stringify(jets().map(({ vertices, ...details }) => details)),
  jet: index => jets()[index].vertices,
  store: type => buildStoreMesh(missileArt.getMissileArt(type)),
  contour(type) {
    const { length, diameter, nosePoints, bodyPoints, finPoints, meshBodyColor, noseColor, finColor } = missileArt.getMissileArt(type);
    return JSON.stringify({ length, diameter, nosePoints, bodyPoints, finPoints, meshBodyColor, noseColor, finColor });
  },
};
