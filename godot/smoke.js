import { createMatch, encodeMatchFrame } from './match.mjs';
import { advanceBattle, applyFlightAction, BATTLE_DISPLAY, STEP } from './simulation.mjs';
import { defaultCountermeasures, defaultLoadout, MISSIONS } from './missions.mjs';

const unit = BATTLE_DISPLAY.worldUnitsPerKilometer;

function check(condition, description) {
  if (!condition) throw new Error('Offline fixture: ' + description);
}

function create(mission, aircraft = 'f15') {
  const team = 'uk', slot = 0, id = 1;
  const match = createMatch([{ id, team, slot, aircraft, name: 'Smoke', loadout: defaultLoadout(aircraft, Boolean(mission.groundTargets)),
    countermeasures: defaultCountermeasures(aircraft) }], 0, mission);
  match.state = 'playing';
  const pilot = match.pilots.get(id);
  function step(...keys) {
    for (const key of keys) {
      pilot.commands.add(key);
      applyFlightAction(pilot.aircraft.flight, key);
    }
    advanceBattle(match.battle, match.controlsFor, STEP);
    pilot.commands.clear();
  }
  return { match, pilot, step, frame: () => JSON.parse(encodeMatchFrame('smoke', match)) };
}

function groundWeapon(type, targetId, lost) {
  const { match, pilot, step, frame } = create(MISSIONS['dover-ground-strike']);
  const { battle } = match;
  const plane = pilot.aircraft;
  const target = battle.groundTargets.find(site => site.id === targetId);
  Object.assign(plane.flight, { x: target.x, z: target.z - unit * 3, heading: Math.PI, course: Math.PI });
  for (const site of battle.groundTargets) site.nextFireAt = Infinity;
  for (const enemy of battle.aircraft.filter(item => item.team !== plane.team)) enemy.destroyedAt = 0;
  if (lost) battle.time = 9.6;
  step('KeyH');
  while (plane.ground.type !== type) step('KeyQ');
  for (let i = 0; plane.ground.selected !== targetId && i < 6; i++) step('KeyY');
  check(plane.ground.selected === targetId, 'target selected');
  step('KeyT');
  step('Space');
  const weapon = battle.groundOrdnance[0];
  check(weapon?.type === type && weapon.target === targetId, 'compatible mount launches ' + type);
  check((type === 'GB-P') === (weapon.launchSpeed === undefined), 'boost applied to rockets only');
  const launched = frame();
  for (let i = 0; i < 850 && battle.groundOrdnance.length; i++) step();
  const result = battle.endedMissiles[0];
  check(result?.id === weapon.id && result.explosion, 'authoritative impact recorded');
  check(lost ? result.explosion.x === target.x + 30 && target.health > 0 : target.health === 0, 'hit or lost-lock result');
  return { launched, impact: frame() };
}

function airport() {
  const { match, pilot, step } = create({ mode: 'free' });
  const { flight } = pilot.aircraft;
  const field = BATTLE_DISPLAY.airfields[pilot.aircraft.team];
  const { runway } = BATTLE_DISPLAY;
  const entry = (runway.lengthM / 2 + 180) * unit / 1000;
  Object.assign(flight, { x: field.x - entry * Math.sin(field.heading), z: field.z + entry * Math.cos(field.heading),
    heading: field.heading, course: field.heading, speed: 315, throttle: .12, altitudeM: 620, fuel: .4 });
  pilot.aircraft.rack.ammo--;
  const removed = Object.keys(pilot.aircraft.stores).find(id => pilot.aircraft.stores[id] === pilot.aircraft.rack.type);
  delete pilot.aircraft.stores[removed];
  pilot.throttle = -1;
  step('KeyB');
  for (let i = 0; i < 5800 && flight.phase !== 'ready' && !match.battle.result; i++) step();
  check(flight.phase === 'ready' && flight.fuel === 1 && flight.altitudeM === 0, 'automatic landing and service');
  check(pilot.aircraft.stores[removed] === pilot.aircraft.rack.type, 'stores rearmed');
  pilot.throttle = 1;
  step('KeyW');
  for (let i = 0; i < 3000 && flight.phase !== 'airborne'; i++) step();
  check(flight.phase === 'airborne' && flight.altitudeM === BATTLE_DISPLAY.flightAltitudeM, 'takeoff and climb');
}

function airWeapon() {
  const { match, pilot, step } = create(MISSIONS['dover-intercept']);
  const { battle } = match;
  const enemy = battle.aircraft.find(aircraft => aircraft.team !== pilot.aircraft.team);
  const { x, z } = pilot.aircraft.flight;
  Object.assign(pilot.aircraft.flight, { heading: 0, course: 0, speed: 880 });
  Object.assign(enemy.flight, { x, z: z - 1.35 * unit, heading: 0, course: 0, speed: 700 });
  match.seats.set(enemy.id, { commands: new Set(), throttle: 0, turn: 0, fireCannon: false });
  const flares = pilot.aircraft.flareRack.ammo, chaff = pilot.aircraft.chaffRack.ammo;
  step('KeyX', 'KeyC', 'Space');
  check(pilot.aircraft.flareRack.ammo === flares - 1 && pilot.aircraft.chaffRack.ammo === chaff - 1, 'countermeasures release');
  for (let i = 0; i < 75; i++) step();
  step('Space');
  check(battle.missiles[0]?.type === 'AIM-9M', 'infrared seeker acquires and fires');
  for (let i = 0; i < 650 && !battle.endedMissiles.length; i++) step();
  const result = battle.endedMissiles[0];
  check(result?.source === pilot.aircraft && (enemy.damageReport || enemy.destroyedAt !== null),
    'aircraft sustains missile damage (' + (result?.endStatus ?? 'in flight') + ')');
}

globalThis.tosSmoke = () => {
  const air = create(MISSIONS['dover-pvp'], 'f14d');
  check(air.match.battle.aircraft.length === 8 && air.pilot.aircraft.radar.mode === 'tws', '4v4 with TWS');
  air.pilot.throttle = 1;
  air.pilot.turn = 1;
  const initial = { ...air.pilot.aircraft.flight };
  for (let i = 0; i < 100; i++) air.step();
  check(air.pilot.aircraft.flight.throttle > initial.throttle && air.pilot.aircraft.flight.heading !== initial.heading,
    'throttle and bank inputs affect flight');
  const raid = create(MISSIONS['dover-factory-defense'] ?? Object.values(MISSIONS).find(mission => mission.raid));
  check(raid.match.battle.aircraft.filter(item => item.role === 'bomber').length === 4 &&
     raid.match.battle.aircraft.filter(item => item.role === 'escort').length === 4, 'factory raid formation');
  airport();
  airWeapon();
  groundWeapon('ARM-S', 'sentry', true);
  groundWeapon('GB-P', 'depot', false);
  return JSON.stringify(groundWeapon('AGM-T', 'relay', false));
};
