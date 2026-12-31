import { PinballView } from './scene.js?v=wormholes';
import { Effects, Impacts } from './effects.js?v=wormholes';

const byId = id => document.getElementById(id);
const ui = Object.fromEntries([
  'app', 'stage', 'table', 'effects', 'stage-label', 'device-cue', 'load-error', 'launch-title', 'power-caption',
  'power-label', 'power-meter', 'power-fill', 'latest-winner', 'people', 'next-player', 'next-label', 'mode', 'history', 'history-count',
  'history-items', 'empty-history', 'reposition', 'reset', 'simultaneous', 'sound', 'fullscreen', 'result', 'result-caption',
  'result-number', 'result-count', 'result-action', 'settings', 'settings-button', 'settings-form',
  'settings-cancel', 'participant-input', 'player-input', 'gift-input', 'preset-input', 'settings-error', 'save-warning'
].map(id => [id, byId(id)]));

const storage = 'gift-pinball-session-v1';
const cues = {
  PortalIn: '웜홀 진입', PortalOut: '웜홀 탈출', ReturnPortal: '재진입 웜홀', Booster: '가속 패드',
  Magnet: '자석 방향 전환', Unstick: '끼인 공을 위로 튕겼어요', Capture: '번호 구멍 도착'
};
const audio = new Impacts();
let view, effects, session, frame;
let power = 0, lastPower = 0, keyPull = false, pointerId = null, startY = 0;
let cueUntil = 0, previousTime = 0, resultSeen = false, roundClaims = 0;
let timingFrames = 0, slowFrames = 0;
let statusHash = '';
let fallbackFull = false;

const getSaved = () => {
  try { return localStorage.getItem(storage) ?? ''; }
  catch { ui['save-warning'].hidden = false; return ''; }
};
const save = () => {
  try { localStorage.setItem(storage, JSON.stringify(session.saved)); }
  catch { ui['save-warning'].hidden = false; }
};
let engine;
function invoke(name, ...args) { return engine[name](...args); }
function read(name, ...args) { return JSON.parse(invoke(name, ...args)); }
const pulling = () => pointerId !== null || keyPull;
const running = () => frame && ['Rail', 'Playing', 'Warping', 'Draining'].includes(frame.state);
const ready = () => frame?.state === 'Ready' && session?.eligible.length > 0 && !ui.settings.open && !resultSeen;

function apply(state) {
  if (state.error) return state.error;
  session = state.session;
  if (state.board) view.build(state.board);
  view.markPockets(session.saved.drawn, session.eligible);
  roundClaims = 0;
  save();
  updateSession();
  statusHash = '';
  return '';
}

function updateSession(claims = []) {
  const { drawn, participants, prizeCount, preset, simultaneous } = session.saved;
  const count = drawn.length + claims.length;
  const previous = claims.at(-1)?.gift ?? drawn.at(-1);
  ui['latest-winner'].textContent = previous ?? '—';
  ui.people.textContent = participants + '명';
  ui['next-label'].textContent = simultaneous ? '남은 참가자' : '다음 차례';
  ui['next-player'].textContent = session.complete ? '완료' : simultaneous ? (prizeCount - count) + '명' : session.order[drawn.length] + '번';
  ui.simultaneous.setAttribute('aria-pressed', simultaneous);
  ui.mode.textContent = preset.length ? '지정 순서에 맞는 구멍만 열려요' : '닫힌 구멍과 자기 번호는 웜홀로 돌아가요';
  ui['history-count'].textContent = count + ' / ' + prizeCount;
  ui['empty-history'].hidden = count > 0;
  const results = drawn.map((gift, index) => ({ player: session.order[index], gift })).concat(claims);
  ui['history-items'].replaceChildren(...results.map(({ player, gift }) => {
    const row = document.createElement('li');
    row.textContent = player + '번 → ' + gift + '번';
    return row;
  }));
  ui.history.scrollTop = ui.history.scrollHeight;
}

function updateStatus() {
  if (!frame || !session) return;
  const last = running() || resultSeen || (frame.retry && !pulling());
  const value = Math.round(100 * (last ? lastPower : power));
  ui['power-caption'].textContent = last ? '직전 발사' : '발사 세기';
  ui['power-label'].textContent = value + '%';
  ui['power-meter'].setAttribute('aria-valuenow', value);
  ui['power-fill'].style.width = value + '%';

  const { drawn, prizeCount, simultaneous } = session.saved;
  const hash = [frame.state, frame.retry, frame.rollingBack, drawn.length, simultaneous, roundClaims, ready(), pulling(), resultSeen, ui.settings.open].join(':');
  if (hash === statusHash) return;
  statusHash = hash;
  const player = session.order[drawn.length];
  if (resultSeen) {
    ui['stage-label'].textContent = session.complete ? '선물 교환 완료' : frame.winner.player + '번 참가자 결과';
    ui['launch-title'].textContent = session.complete ? '모든 추첨이 끝났습니다' : '다음 참가자에게 발사 차례를 넘기세요';
  } else if (session.complete) {
    ui['stage-label'].textContent = '선물 교환 완료';
    ui['launch-title'].textContent = '새 추첨으로 다시 시작할 수 있어요';
  } else if (running() && frame.round) {
    ui['stage-label'].textContent = '동시 발사 진행 중 · ' + (drawn.length + roundClaims) + ' / ' + prizeCount;
    ui['launch-title'].textContent = frame.rollingBack ? '공이 발사대로 돌아오는 중' : '먼저 도착한 공부터 선물을 확정해요';
  } else if (running()) {
    ui['stage-label'].textContent = player + '번 참가자 진행 중';
    ui['launch-title'].textContent = frame.rollingBack ? '공이 발사대로 돌아오는 중'
      : frame.state === 'Rail' ? '발사로 끝을 넘으면 추첨이 시작돼요'
      : frame.state === 'Warping' ? '공이 웜홀을 통과하는 중' : '공이 들어간 번호 구멍이 당첨돼요';
  } else if (!session.eligible.length) {
    ui['stage-label'].textContent = '추첨 설정 확인';
    ui['launch-title'].textContent = session.poolCanStart ? '자기 번호를 제외하려면 새 추첨을 시작하세요'
      : '추첨 설정에서 다른 선물 번호를 등록하세요';
  } else if (simultaneous) {
    ui['stage-label'].textContent = '동시 발사 · 남은 ' + (prizeCount - drawn.length) + '명';
    ui['launch-title'].textContent = pulling() ? '놓으면 모든 공이 발사돼요'
      : frame.retry ? '발사 세기가 부족했어요. 다시 당겨 주세요.' : '손잡이를 당겨 남은 참가자 모두 발사';
  } else {
    ui['stage-label'].textContent = player + '번 참가자 차례  ·  ' + (drawn.length + 1) + ' / ' + prizeCount;
    ui['launch-title'].textContent = pulling() ? '놓으면 공이 발사돼요'
      : frame.retry ? '발사 세기가 부족했어요. 같은 참가자가 다시 당겨 주세요.' : '손잡이를 아래로 당겨 발사';
  }
  ui['settings-button'].disabled = running() || resultSeen;
  ui.simultaneous.disabled = running() || resultSeen || ui.settings.open || pulling();
  ui.reposition.disabled = !ready() || pulling();
  ui.reset.disabled = running() || resultSeen || !session.poolCanStart || (!drawn.length && !session.invalidPreset);
  ui.stage.dataset.ready = ready();
  ui.stage.dataset.pulling = pulling();
}

function cue(text) {
  ui['device-cue'].textContent = text;
  ui['device-cue'].hidden = false;
  cueUntil = performance.now() + 1280;
}

function reveal(result, results) {
  if (resultSeen) return;
  resultSeen = true;
  apply(read('Read'));
  ui['result-caption'].textContent = results ? '동시 추첨 결과' : result.player + '번 참가자가 뽑은 선물';
  ui['result-number'].textContent = results ? results.length + '명' : result.gift;
  ui['result-count'].textContent = results ? '참가자별 선물 번호는 추첨 현황에 표시됩니다' : result.complete ? '모든 추첨이 끝났습니다'
    : '당첨 ' + session.saved.drawn.length + ' / ' + session.saved.prizeCount;
  ui['result-action'].textContent = session.complete ? '결과 닫기' : '다음 참가자';
  ui.result.hidden = false;
  ui['result-action'].focus({ preventScroll: true });
  effects.celebrate();
}

function next() {
  if (!resultSeen) return;
  resultSeen = false;
  power = lastPower = 0;
  ui.result.hidden = true;
  ui['device-cue'].hidden = true;
  apply(read('Next'));
  frame = read('Advance', 0);
  updateStatus();
  ui.stage.focus({ preventScroll: true });
}

function draw(now) {
  const dt = previousTime ? Math.max(0, Math.min((now - previousTime) / 1000, .085)) : 0;
  previousTime = now;
  if (keyPull) power = Math.min(1, power + dt * 1.04);
  frame = read('Advance', dt);
  const visible = ['Rail', 'Playing', 'Warping', 'Draining'].includes(frame.state)
    || (frame.state === 'Ready' && !session.complete);
  view.render(frame, power, visible, dt);
  for (const impact of frame.impacts) {
    audio.play(impact);
    effects.hit(view, impact);
    const message = cues[impact.kind] ?? (impact.impulse > 3.5 && impact.kind === 'Spinner' ? '회전 장애물 충돌'
      : impact.impulse > 3.5 && impact.kind === 'Slingshot' ? '슬링샷 반동' : null);
    if (message) cue(message);
  }
  if (frame.winner || frame.round?.complete) reveal(frame.winner, frame.round?.results);
  else if (frame.round && frame.round.results.length !== roundClaims) {
    const claims = frame.round.results;
    roundClaims = claims.length;
    const closed = session.saved.drawn.concat(claims.map(result => result.gift));
    const reserved = new Set(closed);
    view.markPockets(closed, session.eligible.filter(gift => !reserved.has(gift)));
    updateSession(claims);
  }
  if (!ui['device-cue'].hidden && now > cueUntil) ui['device-cue'].hidden = true;
  effects.render(dt);
  if (frame.round) effects.labelBalls(view);
  updateStatus();
  if (running() && view.limitDpr > 1 && dt > 0) {
    timingFrames++;
    if (dt > .027) slowFrames++;
    if (timingFrames >= 65) {
      if (slowFrames > 13) { view.limitDpr = 1; view.resize(); }
      timingFrames = slowFrames = 0;
    }
  }
  requestAnimationFrame(draw);
}

function release() {
  const charge = power;
  power = 0;
  if (ready() && invoke('Launch', charge)) {
    lastPower = charge;
    frame = read('Advance', 0);
  }
  updateStatus();
}

function dragPower(clientY) {
  const travel = Math.max(105, Math.min(ui.stage.clientHeight * .25, 160));
  power = Math.max(0, Math.min(1, (clientY - startY) / travel));
}

ui.stage.addEventListener('pointerdown', event => {
  if (!ready() || pulling() || event.button !== 0 || event.target.closest('button, #result')) return;
  audio.unlock();
  startY = event.clientY;
  pointerId = event.pointerId;
  ui.stage.setPointerCapture(pointerId);
  ui.stage.focus({ preventScroll: true });
  event.preventDefault();
  updateStatus();
});
ui.stage.addEventListener('pointermove', event => {
  if (event.pointerId !== pointerId) return;
  dragPower(event.clientY);
  updateStatus();
});
ui.stage.addEventListener('pointerup', event => {
  if (event.pointerId !== pointerId) return;
  dragPower(event.clientY);
  pointerId = null;
  release();
});
function cancelPull() {
  if (!pulling()) return;
  if (pointerId != null && ui.stage.hasPointerCapture(pointerId)) ui.stage.releasePointerCapture(pointerId);
  pointerId = null;
  keyPull = false;
  power = 0;
  updateStatus();
}
ui.stage.addEventListener('pointercancel', cancelPull);
ui.stage.addEventListener('lostpointercapture', () => { if (pointerId !== null) cancelPull(); });
window.addEventListener('blur', cancelPull);
window.addEventListener('keydown', event => {
  if (event.code !== 'Space' || event.repeat || !ready() || pulling() || event.target.closest('input, textarea, button, dialog')) return;
  event.preventDefault();
  keyPull = true;
  audio.unlock();
  updateStatus();
});
window.addEventListener('keyup', event => {
  if (event.code !== 'Space' || !keyPull) return;
  event.preventDefault();
  keyPull = false;
  release();
});
ui['result-action'].addEventListener('click', next);
ui.simultaneous.addEventListener('click', () => {
  if (!frame || running() || resultSeen || pulling()) return;
  apply(read('SetSimultaneous', !session.saved.simultaneous));
  frame = read('Advance', 0);
  updateStatus();
});
ui.sound.addEventListener('click', () => {
  audio.enabled = !audio.enabled;
  ui.sound.textContent = audio.enabled ? '효과음 켬' : '효과음 끔';
  ui.sound.setAttribute('aria-pressed', audio.enabled);
  if (audio.enabled) audio.unlock();
});
ui.fullscreen.addEventListener('click', async () => {
  if (document.fullscreenElement) {
    await document.exitFullscreen();
    return;
  }
  if (!fallbackFull && document.documentElement.requestFullscreen && document.fullscreenEnabled) {
    try { await document.documentElement.requestFullscreen(); return; }
    catch { /* Restricted embeds can still show an expanded in-page layout. */ }
  }
  fallbackFull = !fallbackFull;
  ui.app.classList.toggle('expanded', fallbackFull);
  ui.fullscreen.textContent = fallbackFull ? '전체 화면 닫기' : '전체 화면';
});
document.addEventListener('fullscreenchange', () => {
  ui.fullscreen.textContent = document.fullscreenElement ? '전체 화면 닫기' : '전체 화면';
});

ui['settings-button'].addEventListener('click', () => {
  if (running() || resultSeen) return;
  cancelPull();
  const data = session.saved;
  ui['participant-input'].value = data.participants;
  ui['player-input'].value = data.playerNumbers?.join(', ') ?? '';
  ui['gift-input'].value = (data.giftNumbers ?? (data.preset.length === data.participants ? data.preset : [] )).join(', ');
  ui['preset-input'].checked = data.preset.length === data.participants;
  ui['settings-error'].hidden = true;
  ui.settings.showModal();
  updateStatus();
});
ui['settings-cancel'].addEventListener('click', () => ui.settings.close());
ui.settings.addEventListener('close', () => { statusHash = ''; updateStatus(); });
ui['settings-form'].addEventListener('submit', event => {
  event.preventDefault();
  const people = Number(ui['participant-input'].value), players = ui['player-input'].value;
  const gifts = ui['gift-input'].value, fixed = ui['preset-input'].checked;
  if (session.saved.drawn.length && !confirm('설정을 적용해 현재 추첨을 새로 시작할까요?')) return;
  const notice = apply(read('SaveSettings', people, players, gifts, fixed));
  ui['settings-error'].textContent = notice;
  ui['settings-error'].hidden = !notice;
  if (!notice) {
    ui.settings.close();
    lastPower = power = 0;
    frame = read('Advance', 0);
    updateStatus();
  }
});
ui.reposition.addEventListener('click', () => {
  if (!ready()) return;
  apply(read('Reposition'));
  frame = read('Advance', 0);
  cue('장치를 새로 배치했어요');
  updateStatus();
});
ui.reset.addEventListener('click', () => {
  if (running() || resultSeen || !session?.poolCanStart || !confirm('현재 기록을 지우고 새 추첨을 시작할까요?')) return;
  apply(read('ResetSession'));
  frame = read('Advance', 0);
  lastPower = power = 0;
  updateStatus();
});

async function start() {
  try {
    view = new PinballView(ui.table, ui.stage);
    effects = new Effects(ui.effects);
    const { dotnet } = await import('./_framework/dotnet.js');
    const runtime = await dotnet.create();
    const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    engine = exports.PinballWeb.BrowserGame;
    apply(read('Open', getSaved()));
    frame = read('Advance', 0);
    updateStatus();
    requestAnimationFrame(draw);
  } catch (error) {
    console.error(error);
    ui['stage-label'].hidden = true;
    ui['load-error'].textContent = '핀볼을 여는 중 문제가 생겼어요. WebGL을 지원하는 브라우저에서 페이지를 새로고침해 주세요.';
    ui['load-error'].hidden = false;
  }
}
void start();
