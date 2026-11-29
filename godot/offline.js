import { createMatch, encodeMatchFrame } from './match.mjs';
import { advanceBattle, applyFlightAction, BATTLE_DISPLAY, isAlive, STEP } from './simulation.mjs';
import { AIRFRAME_LOADOUTS, defaultCountermeasures, defaultLoadout, GROUND_WEAPONS, MISSIONS,
  validateCountermeasures, validateLoadout } from './missions.mjs';
import { acceptTutorialAction, tutorialActive } from './tutorial.mjs';

const freeFlight = { id: 'free', name: '自由试飞', mode: 'free', map: 'dover', objective: '熟悉飞机与多佛海峡。' };
const training = { id: 'tutorial', name: '入门教程', mode: 'practice', map: 'dover', objective: '跟随分步引导练习飞行与武器。' };
let match;
let pilot;

function start(missionId, airframe, team, customization) {
  const practice = missionId === 'tutorial';
  const mission = missionId === 'free' ? freeFlight : practice ? MISSIONS['dover-pvp'] : MISSIONS[missionId];
  const strike = Boolean(mission.groundTargets);
  if (practice) airframe = 'f15';
  const { loadout, countermeasures, callsign } = JSON.parse(customization);
  const player = {
    aircraft: airframe, team: mission.mode === 'pvp' && !practice ? team : 'uk', name: callsign || '玩家', slot: 0, id: 1,
    loadout: !practice && validateLoadout(airframe, loadout, strike) || defaultLoadout(airframe, strike),
    countermeasures: !practice && validateCountermeasures(airframe, countermeasures) || defaultCountermeasures(airframe),
  };
  match = createMatch([player], 0, mission, practice);
  pilot = match.pilots.get(player.id);
  match.state = 'playing';
  return JSON.stringify({ player: pilot.seat, mission: practice ? training : mission });
}

function tick(throttle, turn, fireCannon, commands) {
  const { battle } = match;
  if (battle.result) return;
  const alive = isAlive(pilot.aircraft);
  Object.assign(pilot, { throttle: alive ? throttle : 0, turn: alive ? turn : 0, fireCannon: alive && fireCannon });
  if (alive && commands) {
    for (const action of commands.split(',')) {
      pilot.commands.add(action);
      if (!tutorialActive(battle)) applyFlightAction(pilot.aircraft.flight, action);
    }
  }
  advanceBattle(battle, match.controlsFor, STEP);
  pilot.commands.clear();
  if (battle.result) match.state = 'finished';
}

function presets(airframe, strike) {
  return JSON.stringify({ loadout: defaultLoadout(airframe, strike), countermeasures: defaultCountermeasures(airframe) });
}

function catalog() {
  return JSON.stringify({ display: BATTLE_DISPLAY, aircraft: AIRFRAME_LOADOUTS,
    missions: [freeFlight, training, ...Object.values(MISSIONS)], groundWeapons: GROUND_WEAPONS });
}

globalThis.tosOffline = {
  catalog, presets, start, tick, frame: () => encodeMatchFrame('offline', match),
  lesson: action => acceptTutorialAction(match.battle, action, pilot.aircraft),
};
