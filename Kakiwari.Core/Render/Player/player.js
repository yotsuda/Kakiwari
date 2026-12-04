// The player of an exported deck. One page plays both roles: the slides for the room ("audience") and the
// speaker's view ("presenter": the slide on screen, the next one, the notes, the time). Presenting opens a
// second window of the same page; the window that opened it keeps the state (which slide, which step, the
// clock) and tells the other what to show. With several monitors each window fills its own; swapping the
// screens swaps what the two windows show, so no window has to move. With one monitor, one window shows
// either role. Served by the editor (?live), it reloads the slides when the deck is saved, keeping the place.
(() => {
  const data = JSON.parse(document.getElementById('kw-data').textContent);
  const ja = (navigator.language || '').toLowerCase().startsWith('ja');
  const T = ja ? {
    present: 'P で発表者ツールを開く',
    start: 'クリックかキーで発表を始めます',
    pressAgain: '許可しました。もう一度 P を押すと発表を始めます',
    fullscreen: 'クリックかキーで全画面にします',
    next: '次', step: (a, b) => `段 ${a} / ${b}`, last: '(最後のスライド。次は黒い画面)', over: '(次で発表を終える)',
    noNotes: '（ノートなし）', end: 'スライドショーの終わり（→ で終了、← で戻る）', black: '黒画面（B で戻る）', white: '白画面（W で戻る）',
    plan: m => `予定 ${m} 分`, notStarted: '最初のクリックで計り始めます', ahead: '先行', behind: '遅れ',
    swap: '⇄ 画面を入れ替え (S)', showSlides: '▶ スライドショーを表示 (S)', showPresenter: '☰ 発表者ツールを表示 (S)',
    move: n => `スライドショー: 画面 ${n} · 次へ (M)`,
    keys: '→ 次  ← 前  番号↵ 移動  B 黒  W 白  T 計時  Esc 全画面を解除',
    blackScreen: '黒い画面', whiteScreen: '白い画面',
  } : {
    present: 'Press P to present with the presenter view',
    start: 'Click or press a key to start presenting',
    pressAgain: 'Allowed. Press P again to start presenting',
    fullscreen: 'Click or press a key to go full screen',
    next: 'Next', step: (a, b) => `step ${a} / ${b}`, last: '(last slide: next is a black screen)', over: '(next: the show ends)',
    noNotes: '(no notes)', end: 'End of the slides (→ to finish, ← to go back)', black: 'Black screen (B to return)', white: 'White screen (W to return)',
    plan: m => `Plan ${m} min`, notStarted: 'the timer starts at the first click', ahead: 'ahead', behind: 'behind',
    swap: '⇄ Swap screens (S)', showSlides: '▶ Show the slides (S)', showPresenter: '☰ Show the presenter view (S)',
    move: n => `Slides on screen ${n} · next (M)`,
    keys: '→ next  ← back  number↵ go to  B black  W white  T timer  Esc leave full screen',
    blackScreen: 'Black screen', whiteScreen: 'White screen',
  };

  let slides = [], steps = [];
  function collect() {
    slides = [...document.querySelectorAll('#deck .slide')];
    steps = slides.map(s => [...s.querySelectorAll('svg')]);   // a built slide holds a picture per step
  }
  collect();

  // ---- movement: what comes in on a click (g.in, marked by the writer from the deck's motion theme) ----
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const ns = 'http://www.w3.org/2000/svg';
  // The same timing curves as the compiler's Transition.Ease and Back: CSS cubic Béziers, solved by bisection.
  const bezier = (x1, y1, x2, y2) => p => {
    const at = (a, b, t) => 3 * a * (1 - t) * (1 - t) * t + 3 * b * (1 - t) * t * t + t * t * t;
    let lo = 0, hi = 1, t = p;
    for (let n = 0; n < 30; n++) { t = (lo + hi) / 2; if (at(x1, x2, t) < p) lo = t; else hi = t; }
    return at(y1, y2, t);
  };
  const ease = bezier(0.4, 0, 0.2, 1);
  const back = bezier(0.45, 0, 0.3, 1.3);
  let playing = null;
  function wedge(cx, cy, from, deg) {   // what a sweep has uncovered: from 'from' through 'deg', clockwise from twelve
    const r = 4000;
    if (deg >= 359.9) return 'M' + (cx - r) + ' ' + (cy - r) + 'h' + 2 * r + 'v' + 2 * r + 'h' + -2 * r + 'z';
    const at = d => ((d - 90) * Math.PI) / 180;
    const [a, b] = [at(from), at(from + deg)];
    return 'M' + cx + ' ' + cy + 'L' + (cx + r * Math.cos(a)) + ' ' + (cy + r * Math.sin(a)) + 'A' + r + ' ' + r + ' 0 ' + (deg > 180 ? 1 : 0) + ' 1 '
      + (cx + r * Math.cos(b)) + ' ' + (cy + r * Math.sin(b)) + 'Z';
  }
  function settle() {
    if (!playing) return;
    cancelAnimationFrame(playing.frame);
    const { svg, under } = playing;
    svg.querySelectorAll('g.in').forEach(g => { g.removeAttribute('clip-path'); g.removeAttribute('transform'); g.style.opacity = ''; });
    svg.querySelectorAll('clipPath.kw').forEach(c => c.remove());
    svg.style.opacity = '';
    if (under) under.classList.remove('under');
    playing = null;
  }
  function play(svg, under) {
    const fade = Number(svg.dataset.fade || 0);
    const groups = [...svg.querySelectorAll('g.in')];
    if (reduce || (!groups.length && !fade)) return;
    const items = groups.map((g, n) => {
      const d = g.dataset, [x, y, w, h] = d.box.split(' ').map(Number);
      const it = { g, fx: d.fx, x: x - 6, y: y - 6, w: w + 12, h: h + 12, delay: +d.delay, dur: +d.dur, rise: +d.rise, over: d.over === '1' };
      if (d.fx.startsWith('wipe') || d.fx === 'sweep') {
        const clip = document.createElementNS(ns, 'clipPath');
        clip.setAttribute('class', 'kw');
        clip.id = 'kw' + n + Math.random().toString(36).slice(2);
        it.shape = document.createElementNS(ns, d.fx === 'sweep' ? 'path' : 'rect');
        clip.appendChild(it.shape);
        svg.appendChild(clip);
        g.setAttribute('clip-path', 'url(#' + clip.id + ')');
        [it.cx, it.cy] = d.c.split(' ').map(Number);
        [it.from, it.deg] = d.a.split(' ').map(Number);
      }
      return it;
    });
    if (fade && under) under.classList.add('under');
    const total = Math.max(fade, ...items.map(it => it.delay + it.dur));
    const t0 = performance.now();
    const rect = (s, x, y, w, h) => { s.setAttribute('x', x); s.setAttribute('y', y); s.setAttribute('width', Math.max(0, w)); s.setAttribute('height', Math.max(0, h)); };
    playing = { svg, under, frame: 0 };
    function frame(now) {
      const ms = now - t0;
      for (const it of items) {
        const p = Math.min(1, Math.max(0, (ms - it.delay) / it.dur)), t = ease(p);
        if (it.fx === 'fade') it.g.style.opacity = t;
        else if (it.fx === 'rise') { it.g.style.opacity = ease(Math.min(1, p * 1.6)); it.g.setAttribute('transform', 'translate(0 ' + (1 - (it.over ? back(p) : t)) * it.rise + ')'); }
        else if (it.fx === 'wipe-up') rect(it.shape, it.x, it.y + it.h * (1 - t), it.w, it.h * t);
        else if (it.fx === 'wipe-right') rect(it.shape, it.x, it.y, it.w * t, it.h);
        else if (it.fx === 'wipe-down') rect(it.shape, it.x, it.y, it.w, it.h * t);
        else if (it.fx === 'sweep') it.shape.setAttribute('d', wedge(it.cx, it.cy, it.from, it.deg * t));
      }
      if (fade) svg.style.opacity = ease(Math.min(1, ms / fade));
      if (ms < total) playing.frame = requestAnimationFrame(frame); else settle();
    }
    frame(t0);
    playing.frame = requestAnimationFrame(frame);
  }

  // ---- the state of the talk, kept by the window that opened the other (the "main" one) ----
  const isPopup = location.hash === '#presenter' && !!window.opener;
  let state = { i: 0, j: 0, ended: false, blank: '', t0: 0, swapped: false };
  let role = isPopup ? 'presenter' : 'audience';
  let popup = null;          // main: the presenter's window, while presenting
  let single = false;        // main: presenting on one monitor (this window shows either role)
  let typed = '';            // a page number being typed in the presenter's view

  const count = document.getElementById('count');
  const cover = document.getElementById('cover');
  const hintBox = document.getElementById('hint');
  let countTimer = 0, hintTimer = 0;
  function hint(text, ms = 3500) {
    hintBox.textContent = text;
    hintBox.classList.add('show');
    clearTimeout(hintTimer);
    if (ms) hintTimer = setTimeout(() => hintBox.classList.remove('show'), ms);
  }

  const peer = () => isPopup ? window.opener : popup && !popup.closed ? popup : null;
  const presenting = () => !!peer() || single;
  // The roles: the main window's own, and the presenter window's. Swapping exchanges them.
  const mainRole = () => state.swapped ? 'presenter' : 'audience';
  const popupRole = () => state.swapped ? 'audience' : 'presenter';

  // Main: change the state, show it here, and tell the other window.
  function apply(change, how) {
    const before = { ...state };
    change(state);
    state.i = Math.max(0, Math.min(slides.length - 1, state.i));
    state.j = Math.max(0, Math.min(steps[state.i].length - 1, state.j));
    role = mainRole();
    render(before, how);
    const other = peer();
    if (other && !isPopup) other.postMessage({ kakiwari: 'state', state: { ...state, audienceScreen: audienceScreen(), presenterScreen: presenterScreen(), screens: screenCount }, role: popupRole(), how, before }, '*');
    if (!isPopup && how !== 'hash') history.replaceState(null, '', '#' + (state.i + 1));
  }

  // Past the black screen at the end: the show is over. The presenter's window closes, the full screen ends, and the
  // window closes itself (an app window, opened with one page in its history, may; a browser tab keeps the page).
  function endShow() {
    if (popup && !popup.closed) popup.close();
    popup = null;
    if (document.fullscreenElement) document.exitFullscreen().catch(() => { });
    window.close();
  }

  // Either window: a command. The popup sends it to the main window, which owns the state.
  function command(name, arg) {
    if (isPopup) { window.opener.postMessage({ kakiwari: 'command', name, arg }, delegate()); return; }
    switch (name) {
      case 'next':
        if (!state.t0 && presenting()) state.t0 = Date.now();   // the clock starts with the first press on
        if (state.ended) { endShow(); return; }
        if (state.j + 1 < steps[state.i].length) apply(s => { s.j++; s.blank = ''; }, 'next');
        else if (state.i + 1 < slides.length) apply(s => { s.i++; s.j = 0; s.blank = ''; });
        else apply(s => { s.ended = true; });
        return;
      case 'prev':
        if (state.ended) { apply(s => { s.ended = false; }); return; }
        if (state.j > 0) apply(s => { s.j--; s.blank = ''; });
        else if (state.i > 0) apply(s => { s.i--; s.j = steps[s.i].length - 1; s.blank = ''; });
        return;
      case 'go': apply(s => { s.i = arg.i; s.j = arg.j ?? 0; s.ended = false; s.blank = ''; }, arg.how); return;
      case 'blank': apply(s => { s.ended = false; s.blank = s.blank === arg ? '' : arg; }); return;
      case 'timer': apply(s => { s.t0 = 0; }); return;
      case 'swap': apply(s => { s.swapped = !s.swapped; }); saveScreens(); return;
      case 'move': return;   // handled where the key was pressed (moveSlides)
    }
  }

  // ---- showing the state ----
  function render(before, how) {
    document.body.classList.toggle('speaker', role === 'presenter');
    if (role === 'audience') renderAudience(before, how);
    else renderPresenter();
  }

  function renderAudience(before, how) {
    settle();
    const { i, j } = state;
    slides.forEach((s, k) => s.classList.toggle('on', k === i));
    steps[i].forEach((g, k) => g.classList.toggle('on', k === j));
    if (how === 'next' && before && before.i === i && before.j + 1 === j) play(steps[i][j], steps[i][j - 1]);
    cover.className = state.ended ? 'black' : state.blank;
    if (!presenting()) {
      count.textContent = (i + 1) + ' / ' + slides.length + (steps[i].length > 1 ? '  ·  ' + (j + 1) + ' / ' + steps[i].length : '');
      count.classList.add('show');
      clearTimeout(countTimer);
      countTimer = setTimeout(() => count.classList.remove('show'), 1200);
    }
    if (document.body.classList.contains('overview')) slides[i].scrollIntoView({ block: 'nearest' });
  }

  // The presenter's view, built once and filled on each change.
  const view = document.getElementById('presenter');
  const $ = sel => view.querySelector(sel);
  const nowFrame = $('.now .frame'), nextFrame = $('.next');
  function picture(frame, svg) {
    frame.querySelectorAll('svg').forEach(s => s.remove());
    if (svg) {
      const copy = svg.cloneNode(true);
      copy.removeAttribute('class');
      copy.style.opacity = '';
      copy.querySelectorAll('clipPath.kw').forEach(c => c.remove());
      copy.querySelectorAll('g.in').forEach(g => { g.removeAttribute('clip-path'); g.removeAttribute('transform'); g.style.opacity = ''; });
      frame.prepend(copy);
    }
  }
  function renderPresenter() {
    const { i, j } = state;
    const n = slides.length, stepCount = steps[i].length;
    picture(nowFrame, steps[i][j]);
    nowFrame.className = 'frame ' + (state.ended ? 'black' : state.blank);
    $('.now .dark').textContent = state.ended ? T.end : state.blank === 'white' ? T.whiteScreen : T.blackScreen;
    $('.point').textContent = data.slides[i]?.label ?? '';
    let label;
    if (j + 1 < stepCount) { picture(nextFrame, steps[i][j + 1]); label = `${T.next}  ${T.step(j + 2, stepCount)}`; }
    else if (i + 1 < n) { picture(nextFrame, steps[i + 1][0]); label = `${T.next}  ${i + 2}. ${data.slides[i + 1]?.label ?? ''}`; }
    else { picture(nextFrame, null); label = `${T.next}  ${state.ended ? T.over : T.last}`; }
    $('.next-label').textContent = label;
    // The note line by line: a line marked `@step(n)` is lit at its click and quiet at the others.
    const notes = data.slides[i]?.notes || [];
    const box = $('.notes');
    box.replaceChildren(...notes.map(n => {
      const p = document.createElement('p');
      p.textContent = n.text;
      if (n.step != null) p.className = n.step === j ? 'now' : 'other';
      return p;
    }));
    if (!notes.length) box.textContent = T.noNotes;
    box.classList.toggle('none', !notes.length);
    box.querySelector('p.now')?.scrollIntoView({ block: 'nearest' });
    $('.position').textContent = typed ? '→ ' + typed : `${i + 1} / ${n}` + (stepCount > 1 ? '  ' + T.step(j + 1, stepCount) : '');
    const status = state.ended ? T.end : state.blank === 'black' ? T.black : state.blank === 'white' ? T.white : '';
    $('.status').textContent = (status ? status + '   ' : '') + T.keys;
    $('.status').classList.toggle('warn', !!status);
    const multi = isPopup || (!!popup && !popup.closed);
    $('.swap').textContent = multi ? T.swap : T.showSlides;
    $('.move').hidden = !(multi && screenCount >= 3 && location.origin !== 'null');
    $('.move').textContent = T.move(audienceNumber() || '?');
    tick();
  }
  function tick() {
    if (role !== 'presenter') return;
    const now = new Date();
    $('.clock').textContent = String(now.getHours()).padStart(2, '0') + ':' + String(now.getMinutes()).padStart(2, '0');
    const ms = state.t0 ? Date.now() - state.t0 : 0;
    const mm = s => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;
    $('.elapsed').textContent = state.t0 ? String(Math.floor(ms / 60000)).padStart(2, '0') + ':' + String(Math.floor(ms / 1000) % 60).padStart(2, '0') : '00:00';
    const pace = $('.pace');
    if (data.minutes && slides.length > 1 && state.t0) {
      // The budget spread evenly over the slides: by slide i the talk should have used i/(N-1) of it.
      const due = data.minutes * 60 * state.i / (slides.length - 1), drift = ms / 1000 - due, late = drift > 0;
      pace.textContent = `${T.plan(data.minutes)} · ${late ? T.behind : T.ahead} ${mm(Math.abs(drift))}`;
      pace.className = 'pace ' + (late && Math.abs(drift) > 30 ? 'behind' : 'ahead');
    } else {
      pace.textContent = data.minutes ? `${T.plan(data.minutes)} · ${T.notStarted}` : '';
      pace.className = 'pace';
    }
  }
  setInterval(tick, 250);
  $('.swap').addEventListener('click', () => command('swap'));
  $('.move').addEventListener('click', () => moveSlides());
  view.querySelectorAll('button').forEach(b => b.addEventListener('mousedown', e => e.preventDefault()));   // never take the keys' focus

  // ---- presenting: the windows on the monitors ----
  // Each window stays full screen on its own monitor; which monitor shows the slides follows the roles.
  let details = null, screenCount = 1;
  const screenKey = s => `${s.left},${s.top},${s.width}x${s.height}`;
  const signature = () => details ? details.screens.map(screenKey).sort().join(';') : '';
  let popupScreen = '';      // main: the presenter window's monitor, as that window reports it
  const mainScreen = () => details ? screenKey(details.currentScreen) : '';
  const audienceScreen = () => state.swapped ? popupScreen : mainScreen();
  const presenterScreen = () => state.swapped ? mainScreen() : popupScreen;
  const audienceNumber = () => details ? details.screens.findIndex(s => screenKey(s) === (isPopup ? state.audienceScreen : audienceScreen())) + 1 : 0;
  function saveScreens() {
    if (!details || single || !popupScreen) return;
    try { localStorage.setItem('kakiwari-screens:' + signature(), JSON.stringify({ audience: audienceScreen(), presenter: presenterScreen() })); } catch { }
  }
  // Handing a key's moment to the other window, so that it may change its full screen (only where the page
  // has an origin: served by the editor, not opened as a file).
  const delegate = () => location.origin !== 'null' ? { targetOrigin: location.origin, delegate: 'fullscreen' } : '*';

  async function present() {
    if (isPopup || presenting()) return;
    if ('getScreenDetails' in window) {
      try { details = await window.getScreenDetails(); } catch { details = null; }
    }
    const screens = details ? details.screens : [];
    screenCount = screens.length || 1;
    if (details && screens.length >= 2) {
      // The saved arrangement for these monitors, else: the presenter where this window is, the slides on
      // another monitor, a landscape one if there is.
      let saved = null;
      try { saved = JSON.parse(localStorage.getItem('kakiwari-screens:' + signature()) || 'null'); } catch { }
      const byKey = k => screens.find(s => screenKey(s) === k);
      // Started by the editor's "Present", the speaker sits at the primary monitor; started by P, where they pressed it.
      const fromEditor = new URLSearchParams(location.search).has('present');
      const speakerScreen = (saved && byKey(saved.presenter)) || (fromEditor && screens.find(s => s.isPrimary)) || details.currentScreen;
      let roomScreen = (saved && byKey(saved.audience)) || screens.find(s => s !== speakerScreen && s.width >= s.height) || screens.find(s => s !== speakerScreen);
      if (roomScreen === speakerScreen) roomScreen = screens.find(s => s !== speakerScreen);
      try { await document.documentElement.requestFullscreen({ screen: roomScreen }); }
      catch { hint(T.pressAgain); return; }   // the permission prompt took the click's moment: one more press
      state.swapped = false;
      popupScreen = screenKey(speakerScreen);
      popup = window.open(location.href.split('#')[0] + '#presenter', 'kakiwari-presenter',
        `left=${speakerScreen.availLeft},top=${speakerScreen.availTop},width=${speakerScreen.availWidth},height=${speakerScreen.availHeight}`);
      if (!popup) { single = true; state.swapped = true; }
    } else if (details) {
      // One monitor: this window shows the presenter's view or the slides (S switches).
      single = true;
      state.swapped = true;
      try { await document.documentElement.requestFullscreen(); } catch { }
    } else {
      // No way to choose monitors (Safari, Firefox, or not allowed): full screen here, the presenter's
      // window wherever the browser opens it, for the speaker to drag.
      try { await document.documentElement.requestFullscreen(); } catch { }
      popup = window.open(location.href.split('#')[0] + '#presenter', 'kakiwari-presenter', 'width=1280,height=760');
      if (!popup) { single = true; state.swapped = true; }
    }
    hintBox.classList.remove('show');
    apply(() => { });
  }

  // Three monitors or more: the slides go to the next monitor the presenter's view is not on. The window
  // showing the slides changes its own full screen, at a key pressed in it, or at a key pressed in the other
  // window and handed over with it.
  async function moveSlides() {
    if (role !== 'audience') {
      const other = peer();
      if (other) other.postMessage({ kakiwari: 'move' }, delegate());
      return;
    }
    if (!('getScreenDetails' in window)) return;
    try { details = details || await window.getScreenDetails(); } catch { return; }
    const screens = details.screens;
    const speakerAt = isPopup ? state.presenterScreen : presenterScreen();
    const here = screenKey(details.currentScreen);
    const others = screens.filter(s => screenKey(s) !== speakerAt);
    if (screens.length < 3 || others.length < 2) return;
    const target = others[(others.findIndex(s => screenKey(s) === here) + 1) % others.length];
    try { await document.documentElement.requestFullscreen({ screen: target }); } catch { return; }
    if (isPopup) window.opener.postMessage({ kakiwari: 'screen', screen: screenKey(target) }, '*');
    else { saveScreens(); apply(() => { }); }
  }
  // ---- messages between the two windows ----
  window.addEventListener('message', async e => {
    const m = e.data;
    if (!m || !m.kakiwari) return;
    if (isPopup) {
      if (m.kakiwari === 'state') { const before = m.before; state = m.state; screenCount = m.state.screens || 1; role = m.role; render(before, m.how); }
      else if (m.kakiwari === 'move') moveSlides();
    } else {
      if (m.kakiwari === 'command') command(m.name, m.arg);
      else if (m.kakiwari === 'move') moveSlides();
      else if (m.kakiwari === 'hello' || m.kakiwari === 'screen') { if (m.screen) popupScreen = m.screen; if (!details && 'getScreenDetails' in window) { try { details = await window.getScreenDetails(); screenCount = details.screens.length; } catch { } } apply(() => { }); }
    }
  });

  if (isPopup) {
    // The presenter's window: opened full screen where the browser allows it; else full screen on its own
    // monitor at the speaker's first click or key.
    setTimeout(() => { if (!document.fullscreenElement) hint(T.fullscreen, 0); }, 600);
    const goFull = () => {
      if (document.fullscreenElement) return;
      document.documentElement.requestFullscreen().then(() => { hintBox.classList.remove('show'); report(); }).catch(() => { });
    };
    // The first press only brings the window to full screen; it does not also go on.
    const first = e => { if (!document.fullscreenElement) { goFull(); e.preventDefault(); e.stopImmediatePropagation(); } };
    document.addEventListener('pointerdown', first, true);
    document.addEventListener('keydown', first, true);
    const report = async () => {
      let screen = '';
      if ('getScreenDetails' in window) { try { details = await window.getScreenDetails(); screen = screenKey(details.currentScreen); } catch { } }
      window.opener.postMessage({ kakiwari: 'hello', screen }, '*');
    };
    report();
    document.addEventListener('fullscreenchange', report);
    window.addEventListener('beforeunload', () => { });
  } else {
    window.addEventListener('beforeunload', () => { if (popup && !popup.closed) popup.close(); });
    // When the presenter's window is closed, this window shows the slides again.
    setInterval(() => { if (popup && popup.closed) { popup = null; state.swapped = false; apply(() => { }); } }, 1000);
  }

  // ---- keys, clicks, swipes ----
  document.addEventListener('keydown', e => {
    const k = e.key;
    if (role === 'presenter' && /^[0-9]$/.test(k)) { typed += k; renderPresenter(); e.preventDefault(); return; }
    if (k === 'Enter' && typed) {
      const n = parseInt(typed, 10) - 1; typed = '';
      command('go', { i: n, j: 0 }); renderPresenter(); e.preventDefault(); return;
    }
    if (k === 'ArrowRight' || k === 'ArrowDown' || k === ' ' || k === 'PageDown' || k === 'Enter' || k === 'n' || k === 'N') command('next');
    else if (k === 'ArrowLeft' || k === 'ArrowUp' || k === 'PageUp' || k === 'Backspace') command('prev');
    else if (k === 'Home') command('go', { i: 0, j: 0 });
    else if (k === 'End') command('go', { i: slides.length - 1, j: 1e9 });
    else if (k === 'b' || k === 'B' || k === '.') command('blank', 'black');
    else if (k === 'w' || k === 'W' || k === ',') command('blank', 'white');
    else if ((k === 't' || k === 'T') && presenting()) command('timer');
    else if ((k === 's' || k === 'S') && presenting()) command('swap');
    else if ((k === 'm' || k === 'M') && presenting()) moveSlides();
    else if ((k === 'p' || k === 'P') && !isPopup && !presenting()) present();
    else if ((k === 'o' || k === 'O') && role === 'audience') document.body.classList.toggle('overview');
    else if (k === 'Escape' && typed) { typed = ''; renderPresenter(); }
    else if (k === 'Escape' && role === 'audience') document.body.classList.remove('overview');
    else if ((k === 'f' || k === 'F') && !presenting()) document.fullscreenElement ? document.exitFullscreen() : document.documentElement.requestFullscreen();
    else return;
    e.preventDefault();
  });
  function bindSlides() {
    slides.forEach((s, k) => s.addEventListener('click', e => {
      if (document.body.classList.contains('overview')) { document.body.classList.remove('overview'); command('go', { i: k, j: 0 }); return; }
      const r = s.getBoundingClientRect();
      e.clientX > r.left + r.width / 3 ? command('next') : command('prev');
    }));
  }
  bindSlides();
  nowFrame.addEventListener('click', () => command('next'));
  let x0 = null;
  document.addEventListener('touchstart', e => { x0 = e.touches[0].clientX; }, { passive: true });
  document.addEventListener('touchend', e => {
    if (x0 === null) return;
    const dx = e.changedTouches[0].clientX - x0;
    if (Math.abs(dx) > 40) dx < 0 ? command('next') : command('prev');
    x0 = null;
  });

  // ---- live: served by the editor, the slides follow the saved deck ----
  function reload(html) {
    const doc = new DOMParser().parseFromString(html, 'text/html');
    const deck = doc.getElementById('deck'), fresh = doc.getElementById('kw-data');
    if (!deck || !fresh) return;
    settle();
    document.getElementById('deck').innerHTML = deck.innerHTML;
    Object.assign(data, JSON.parse(fresh.textContent));
    collect();
    bindSlides();
    if (!isPopup) apply(() => { });
    else render(null, 'reload');
  }
  if (new URLSearchParams(location.search).has('live') && 'EventSource' in window) {
    const events = new EventSource('events');
    events.addEventListener('changed', async () => {
      try { reload(await (await fetch(location.pathname + '?fresh=' + Date.now())).text()); } catch { }
    });
  }

  // ---- start ----
  const fromHash = () => { const n = parseInt(location.hash.slice(1), 10); return isNaN(n) ? 0 : n - 1; };
  if (!isPopup) {
    window.addEventListener('hashchange', () => { if (location.hash !== '#presenter') command('go', { i: fromHash(), j: 0, how: 'hash' }); });
    state.i = fromHash();
    apply(() => { }, 'hash');
    hint(T.present, 5000);
    // Opened by the editor's "Present": start presenting at the first click or key.
    if (new URLSearchParams(location.search).has('present')) {
      const start = e => {
        document.removeEventListener('pointerdown', start, true);
        document.removeEventListener('keydown', start, true);
        if (!presenting()) { e.preventDefault(); e.stopPropagation(); present(); }
      };
      hint(T.start, 0);
      document.addEventListener('pointerdown', start, true);
      document.addEventListener('keydown', start, true);
    }
  } else render(null, null);
})();
