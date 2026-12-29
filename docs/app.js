/* Skydrop site interactions */
(function () {
  'use strict';

  const $ = (sel, root) => (root || document).querySelector(sel);
  const $$ = (sel, root) => Array.from((root || document).querySelectorAll(sel));
  const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const desktopHover = window.matchMedia('(hover: hover) and (pointer: fine) and (min-width: 901px)');

  const svgIcon = (name, cls) => `<svg class="${cls || 'ic'}" aria-hidden="true"><use href="#i-${name}"/></svg>`;

  /* Status live region for copy buttons */
  const live = document.createElement('div');
  live.className = 'sr-only';
  live.setAttribute('role', 'status');
  live.setAttribute('aria-live', 'polite');
  document.body.appendChild(live);

  /* ---------- S01 top bar ---------- */
  const topbar = $('#topbar');
  if (topbar) {
    try {
      if (sessionStorage.getItem('skydrop-topbar') === 'hidden') topbar.hidden = true;
    } catch (e) {}
    const hide = $('.tb-hide', topbar);
    if (hide) {
      hide.addEventListener('click', () => {
        topbar.hidden = true;
        try { sessionStorage.setItem('skydrop-topbar', 'hidden'); } catch (e) {}
        const brand = $('.brand');
        if (brand) brand.focus({ preventScroll: true });
      });
    }
  }

  /* ---------- S02 navigation ---------- */
  const nav = $('#nav');
  if (nav) {
    const onScroll = () => nav.classList.toggle('is-scrolled', window.scrollY > 180);
    onScroll();
    window.addEventListener('scroll', onScroll, { passive: true });

    const burger = $('.nav-burger', nav);
    const drawer = $('#navDrawer', nav);
    const setDrawer = (open) => {
      if (!burger || !drawer) return;
      burger.setAttribute('aria-expanded', String(open));
      drawer.hidden = !open;
      nav.classList.toggle('nav-open', open);
    };
    if (burger && drawer) {
      burger.addEventListener('click', () => setDrawer(drawer.hidden));
      drawer.addEventListener('click', (e) => {
        if (e.target.closest('a')) setDrawer(false);
      });
      document.addEventListener('keydown', (e) => {
        if (e.key === 'Escape' && !drawer.hidden) {
          setDrawer(false);
          burger.focus();
        }
      });
      document.addEventListener('click', (e) => {
        if (!drawer.hidden && !nav.contains(e.target)) setDrawer(false);
      });
      window.addEventListener('resize', () => {
        if (window.innerWidth > 900) setDrawer(false);
      });
    }
  }

  /* ---------- S03 hero demo ---------- */
  const heroPanel = $('#heroPanel');
  if (heroPanel) {
    const appBody = $('#heroAppBody');
    const appUrlEl = $('#heroUrl');
    const heroStatusText = $('#heroStatusText');
    const cpStatus = $('#cpStatus');
    const cpPrompt = $('#cpPrompt');
    const cpModeCap = $('#cpModeCap');
    const cpTask = $('#cpTask');
    const cpTimer = $('#cpTimer');
    const cpSteps = $('#cpSteps');
    const confirmPop = $('#confirmPop');
    const cpopNum = $('#cpopNum');
    const cpopAction = $('#cpopAction');
    const cpopIn = $('#cpopIn');
    const cpStop = $('#cpStop');
    const voiceText = $('#voiceText');
    const segBtns = $$('.cp-seg button', heroPanel);
    const cpModes = {
      dry: 'Shows every step and clicks nothing.',
      background: 'Acts inside the chosen window, so your pointer never moves.',
      drive: 'Moves the pointer itself. Touch the mouse and it yields.'
    };

    const inboxSide = `
      <aside class="app-side">
        <span class="compose">${svgIcon('plus')}Compose</span>
        <span class="nav-item is-on">${svgIcon('inbox')}Inbox<b>2</b></span>
        <span class="nav-item">${svgIcon('star')}Starred</span>
        <span class="nav-item">${svgIcon('clock')}Snoozed</span>
        <span class="nav-item">${svgIcon('send')}Sent</span>
        <span class="nav-item">${svgIcon('file')}Drafts</span>
      </aside>`;
    const appTop = (word, search, initial) => `
      <div class="app-top">
        <span class="app-burger">${svgIcon('menu')}</span>
        <span class="app-word">${word}</span>
        <span class="app-search">${svgIcon('search')}<span>${search}</span></span>
        <span class="app-topright"><span class="tb-ic">${svgIcon('help')}</span><span class="tb-ic">${svgIcon('settings')}</span><span class="avatar">${initial || 'S'}</span></span>
      </div>`;

    const appScenes = {
      email: appTop('Inbox', 'Search mail', 'S') + `
        <div class="app-main">
          ${inboxSide}
          <section class="app-pane">
            <div class="pane-tools">${svgIcon('reply')}${svgIcon('reply')}${svgIcon('send')}${svgIcon('archive')}${svgIcon('trash')}${svgIcon('more')}</div>
            <div class="pane-subject">Follow-up visit <span class="inbox-tag">Inbox</span></div>
            <div class="pane-sender"><span class="avatar">PN</span><div><b>Priya Nair</b> <span class="muted">&lt;priya@northwind.example&gt;</span><small>to me · 9:12 AM</small></div></div>
            <div class="pane-msg"><p>Hi Sam,</p><p>Thursday at 3:30 is open. Shall I book that for you?</p><p>Priya, Northwind Physio</p></div>
            <div class="pane-reply">
              <span class="reply-chip">${svgIcon('reply')}Priya Nair</span>
              <p class="typed">Thursday at 3:30 works. See you then.<span class="caret"></span></p>
              <div class="reply-actions"><span class="send">Send</span><span class="ra-ic">${svgIcon('mail')}</span><span class="ra-ic">${svgIcon('file')}</span><span class="ra-ic">${svgIcon('calendar')}</span><span class="ra-ic">${svgIcon('trash')}</span></div>
            </div>
          </section>
        </div>`,
      video: appTop('Tube', 'pivot tables for beginners', 'S') + `
        <div class="app-main">
          <div class="app-page">
            <div class="page-kicker">Search results · made-up data</div>
            <div class="page-filters"><span class="is-on">All</span><span>Guides</span><span>Short</span><span>For work</span></div>
            <div class="vid-grid">
              <article class="vid-card"><div class="vid-thumb vt-a"><span>Pivot</span><b>6:12</b></div><h4>Pivot tables in 6 minutes</h4><p>A short made-up guide</p></article>
              <article class="vid-card is-target"><div class="vid-thumb vt-b"><span>Start to finish</span><b>9:48</b><i class="page-target"></i></div><h4>Pivot tables, start to finish</h4><p>A longer made-up guide</p></article>
              <article class="vid-card"><div class="vid-thumb vt-c"><span>Sort &amp; filter</span><b>4:05</b></div><h4>Sorting and filtering</h4><p>A short made-up guide</p></article>
            </div>
            <div class="page-row-note"><b>Opened result 2</b><span>Reading the description</span></div>
          </div>
        </div>`,
      recipe: appTop('Kitchen', 'lentil soup', 'S') + `
        <div class="app-main">
          <div class="app-page recipe-page">
            <div class="recipe-head">
              <div><div class="page-kicker">Dinner · serves 4</div><h3>Lemon lentil soup</h3><p class="recipe-meta">35 minutes · one pot · made-up recipe</p></div>
              <div class="recipe-photo"></div>
            </div>
            <div class="recipe-cols">
              <div><h4>Ingredients</h4><ul><li>1 cup red lentils</li><li>1 lemon</li><li>2 carrots</li><li>1 litre stock</li></ul></div>
              <div><h4>Steps</h4><ol><li>Soften the carrots.</li><li>Add lentils and stock.</li><li>Simmer for 20 minutes.</li><li>Finish with lemon.</li></ol></div>
            </div>
            <div class="page-row-note"><b>Ingredients read aloud</b><span>Ask for the next step whenever you like</span></div>
          </div>
        </div>`,
      booking: appTop('Northwind Physio', 'book a visit', 'S') + `
        <div class="app-main">
          <div class="app-page booking-page">
            <div class="booking-cols">
              <div class="booking-form">
                <div class="page-kicker">Book a visit · made-up clinic</div>
                <h3>Choose a time</h3>
                <div class="field-label">Day</div>
                <div class="chip-row"><span>Wed 25</span><span class="is-on">Thu 26</span><span>Fri 27</span></div>
                <div class="field-label">Time</div>
                <div class="chip-row"><span>2:00 pm</span><span class="is-on">3:30 pm</span><span>4:15 pm</span></div>
                <div class="field-grid"><label>Name<input value="Sam Taylor" readonly></label><label>Email<input value="sam@example.com" readonly></label></div>
              </div>
              <aside class="booking-summary"><div class="page-kicker">Your visit</div><b>Thursday at 3:30 pm</b><p>Northwind Physio<br>Made-up address, 12 River Road</p><span class="booking-btn">Book appointment</span><small>Skydrop will ask before booking.</small></aside>
            </div>
          </div>
        </div>`
    };

    const scenes = [
      {
        id: 'email', app: 'email', url: 'inbox.example', status: 'Working', state: 'working', slotState: 'ready',
        prompt: 'Ask Skydrop to do something', task: 'Reply to Priya', timer: '0:08',
        voice: 'Reply to Priya at Northwind. Thursday at 3:30 works.',
        steps: [
          { text: 'Heard “reply to Priya”', time: '0.9 s', state: 'done' },
          { text: 'Opened the email', time: '0.6 s', state: 'done' },
          { text: 'Clicked Reply', time: '0.4 s', state: 'done' },
          { text: 'Typed the reply', time: '1.3 s', state: 'done' },
          { text: 'Press Send', time: 'in 3 s', state: 'active' },
          { text: 'Checked it was sent', time: '', state: 'pending' }
        ],
        confirm: { show: true, label: 'Press Send', seconds: 3 }
      },
      {
        id: 'video', app: 'video', url: 'video.example/results', status: 'Working', state: 'working', slotState: 'ready',
        prompt: 'Ask Skydrop to do something', task: 'Find a video', timer: '0:05',
        voice: 'Find a short guide on pivot tables.',
        steps: [
          { text: 'Heard “find a video on pivot tables”', time: '0.8 s', state: 'done' },
          { text: 'Opened the browser', time: '0.5 s', state: 'done' },
          { text: 'Typed the search', time: '0.9 s', state: 'done' },
          { text: 'Pressed Enter', time: '0.4 s', state: 'done' },
          { text: 'Opened result 2', time: 'now', state: 'active' },
          { text: 'Checked it is the right guide', time: '', state: 'pending' }
        ],
        confirm: { show: false }
      },
      {
        id: 'recipe', app: 'recipe', url: 'kitchen.example/lentil-soup', status: 'Reading', state: 'thinking', slotState: 'ready',
        prompt: 'Ask Skydrop to do something', task: 'Open the recipe', timer: '0:04',
        voice: 'Open the lentil soup recipe and read the ingredients.',
        steps: [
          { text: 'Heard “open the lentil soup recipe”', time: '1.0 s', state: 'done' },
          { text: 'Opened the page', time: '0.7 s', state: 'done' },
          { text: 'Skipped the pop-up', time: '0.4 s', state: 'done' },
          { text: 'Scrolled to ingredients', time: '0.5 s', state: 'done' },
          { text: 'Read the ingredients', time: 'now', state: 'active' },
          { text: 'Waited for your next request', time: '', state: 'pending' }
        ],
        confirm: { show: false }
      },
      {
        id: 'booking', app: 'booking', url: 'northwind.example/book', status: 'Needs you', state: 'paused', slotState: 'ready',
        prompt: 'Ask Skydrop to do something', task: 'Book Thursday 3:30', timer: '0:12',
        voice: 'Book Thursday at 3:30 with Northwind Physio.',
        steps: [
          { text: 'Heard “book Thursday at 3:30”', time: '0.9 s', state: 'done' },
          { text: 'Opened the booking page', time: '0.6 s', state: 'done' },
          { text: 'Picked Thursday', time: '0.5 s', state: 'done' },
          { text: 'Picked 3:30 pm', time: '0.4 s', state: 'done' },
          { text: 'Press Book', time: 'in 3 s', state: 'active' },
          { text: 'Checked the booking', time: '', state: 'pending' }
        ],
        confirm: { show: true, label: 'Press Book', seconds: 3 }
      }
    ];

    let sceneIdx = 0;
    let demoPlaying = true;
    let demoTimer = null;
    let mode = 'background';

    const setMode = (next) => {
      if (!cpModes[next]) next = 'background';
      mode = next;
      segBtns.forEach((b) => {
        const on = b.dataset.mode === next;
        b.classList.toggle('is-on', on);
        b.setAttribute('aria-pressed', String(on));
      });
      cpModeCap.textContent = cpModes[next];
    };

    const renderSteps = (steps) => {
      cpSteps.innerHTML = steps.map((s) => {
        const ic = s.state === 'done' ? svgIcon('check') : '';
        return `<li class="cp-step is-${s.state}"><span class="cp-step-ic" aria-hidden="true">${ic}</span><span class="cp-step-tx">${s.text}</span><span class="cp-step-tm">${s.time}</span></li>`;
      }).join('');
    };

    const renderScene = (idx) => {
      const s = scenes[idx];
      if (!s) return;
      appBody.innerHTML = appScenes[s.app];
      if (appUrlEl) appUrlEl.textContent = s.url;
      if (heroStatusText) heroStatusText.textContent = 'Screen → OpenAI';
      cpStatus.textContent = s.status;
      heroPanel.dataset.state = s.state;
      cpPrompt.textContent = s.prompt;
      cpTask.textContent = s.task;
      cpTimer.textContent = s.timer;
      renderSteps(s.steps);
      if (confirmPop) {
        confirmPop.hidden = !s.confirm.show;
        if (s.confirm.show) {
          cpopNum.textContent = String(s.confirm.seconds);
          cpopAction.textContent = s.confirm.label;
          cpopIn.textContent = 'in ' + s.confirm.seconds + ' s';
        }
      }
      voiceText.textContent = s.voice;
      setMode('background');
    };

    const stopAuto = () => {
      if (demoTimer) { clearInterval(demoTimer); demoTimer = null; }
    };
    const startAuto = () => {
      stopAuto();
      /* keep the hero settled on the inbox scene */
    };

    segBtns.forEach((b) => b.addEventListener('click', () => setMode(b.dataset.mode)));

    if (cpStop) {
      cpStop.addEventListener('click', () => {
        demoPlaying = !demoPlaying;
        cpStop.classList.toggle('is-stopped', !demoPlaying);
        const span = $('span', cpStop);
        const use = $('use', cpStop);
        if (span) span.textContent = demoPlaying ? 'Stop' : 'Start';
        if (use) use.setAttribute('href', demoPlaying ? '#i-stop' : '#i-play');
        cpStop.setAttribute('aria-label', demoPlaying ? 'Stop the demo' : 'Start the demo');
        if (demoPlaying) {
          renderScene(sceneIdx);
        } else {
          cpStatus.textContent = 'Paused';
          heroPanel.dataset.state = 'paused';
        }
      });
    }

    const cpopCancel = $('#cpopCancel');
    const cpopNow = $('#cpopNow');
    if (cpopCancel) {
      cpopCancel.addEventListener('click', () => {
        confirmPop.hidden = true;
        cpStatus.textContent = 'Paused';
        heroPanel.dataset.state = 'paused';
        const active = $('.cp-step.is-active', cpSteps);
        if (active) {
          active.classList.remove('is-active');
          active.classList.add('is-skipped');
          const tm = $('.cp-step-tm', active);
          if (tm) tm.textContent = 'cancelled';
        }
      });
    }
    if (cpopNow) {
      cpopNow.addEventListener('click', () => {
        confirmPop.hidden = true;
        $$('.cp-step', cpSteps).forEach((li) => {
          if (!li.classList.contains('is-done')) {
            li.classList.remove('is-active', 'is-pending');
            li.classList.add('is-done');
            const ic = $('.cp-step-ic', li);
            if (ic) ic.innerHTML = svgIcon('check');
            const tm = $('.cp-step-tm', li);
            if (tm && !tm.textContent) tm.textContent = '0.3 s';
          }
        });
        cpStatus.textContent = 'Done';
        heroPanel.dataset.state = 'done';
        cpTimer.textContent = '0:13';
      });
    }

    renderScene(0);
    startAuto();
  }

  /* ---------- S05 how cards ---------- */
  const howCards = $$('#howCards .how-card');
  if (howCards.length) {
    const activate = (card) => {
      howCards.forEach((c) => {
        const on = c === card;
        c.classList.toggle('is-active', on);
        const b = $('button', c);
        if (b) b.setAttribute('aria-expanded', String(on));
      });
    };
    howCards.forEach((card) => {
      const b = $('button', card);
      if (b) b.addEventListener('click', () => activate(card));
      const hoverAct = (e) => {
        if (window.innerWidth > 900 && (!e.pointerType || e.pointerType === 'mouse')) activate(card);
      };
      card.addEventListener('pointerenter', hoverAct);
      card.addEventListener('mouseenter', hoverAct);
      card.addEventListener('focusin', () => {
        if (window.innerWidth > 900) activate(card);
      });
    });
  }

  /* ---------- S06 companion ---------- */
  const compStage = $('#compStage');
  if (compStage) {
    const compStates = {
      idle: ['Idle', 'Hovers by cursor'],
      listening: ['Listening', 'Ripples follow your voice'],
      thinking: ['Thinking', 'Gleams as it plans'],
      working: ['Working', 'Glides to the target and acts'],
      paused: ['Paused', 'Amber and still. You have control'],
      error: ['Error', 'One shake and a plain message'],
      done: ['Done', 'Landed and verified']
    };
    const compAlt = {
      idle: 'Follows your pointer',
      listening: 'Glows while you speak',
      thinking: 'Lights up while planning',
      working: 'Moves there, then clicks',
      paused: 'Stopped safely, waiting for you',
      error: 'Shakes once and explains',
      done: 'Green and finished'
    };
    const compName = $('#compName');
    const compSub = $('#compSub');
    const compBtns = $$('.dl-btn');
    compBtns.forEach((btn) => {
      btn.addEventListener('click', () => {
        const key = btn.dataset.state;
        if (!compStates[key]) return;
        const wasOn = btn.classList.contains('is-on');
        compBtns.forEach((b) => {
          const on = b === btn;
          b.classList.toggle('is-on', on);
          b.setAttribute('aria-pressed', String(on));
        });
        compStage.dataset.state = key;
        const sub = wasOn && compAlt[key] ? compAlt[key] : compStates[key][1];
        compStage.setAttribute('aria-label', 'Skydrop companion in the ' + compStates[key][0] + ' state: ' + sub);
        compName.textContent = compStates[key][0];
        compSub.textContent = sub;
      });
    });
  }
  const compSection = $('.comp');
  if (compStage && compSection) {
    const setCompScroll = () => {
      if (reduceMotion) { compStage.style.setProperty('--sp', '.5'); return; }
      const r = compSection.getBoundingClientRect();
      const vh = window.innerHeight || 800;
      const p = Math.min(1, Math.max(0, (vh - r.top) / (r.height + vh)));
      compStage.style.setProperty('--sp', p.toFixed(4));
    };
    window.addEventListener('scroll', setCompScroll, { passive: true });
    window.addEventListener('resize', setCompScroll);
    setCompScroll();
  }

  /* ---------- S07 use cases ---------- */
  const ucScene = $('#ucScene');
  if (ucScene) {
    const ucItems = $$('#ucList > li');
    const ucChipTop = $('#ucChipTop');
    const ucPanelEl = $('#ucPanel');
    const ucWindowEl = $('#ucWindow');
    const ucChipBot = $('#ucChipBot');
    const ucCount = $('#ucCount');
    const mkBar = (name, right) => `<div class="mk-bar"><span class="mk-logo">${name}</span>${right || ''}</div>`;

    const ucScenes = [
      {
        gm: true, top: 'Reply to Maya: Sunday works, see you at 6.', bot: 'Listening', count: '1 of 6'
      },
      {
        url: 'video.example/results', top: 'Listening · 2 of 5', bot: 'Searching', count: '2 of 5',
        html: mkBar('Tube', `<span class="mk-search">pivot tables for beginners</span>`) + `
          <div class="mk-video">
            <div class="mk-pills"><span class="is-on">All</span><span>Guides</span><span>Short</span></div>
            <div class="mk-vids">
              <div class="mk-vid"><span class="mk-thumb th-a"><b>Pivot</b><i>6:12</i></span><strong>Pivot tables in 6 minutes</strong><small>Made-up guide</small></div>
              <div class="mk-vid is-target"><span class="mk-thumb th-b"><b>Start to finish</b><i>9:48</i></span><strong>Pivot tables, start to finish</strong><small>Made-up guide</small><i class="mk-cursor"></i></div>
              <div class="mk-vid"><span class="mk-thumb th-c"><b>Sort &amp; filter</b><i>4:05</i></span><strong>Sorting and filtering</strong><small>Made-up guide</small></div>
            </div>
          </div>`
      },
      {
        url: 'northwind.example/book', top: 'Listening · 3 of 4', bot: 'Picking a time', count: '3 of 4',
        html: mkBar('Northwind Physio', `<span class="mk-pill">Book a visit</span>`) + `
          <div class="mk-book">
            <div class="mk-steps"><span class="is-done">1 Visit</span><span class="is-on">2 Time</span><span>3 Details</span></div>
            <div class="mk-label">Choose a day</div>
            <div class="mk-days"><span>Wed 25</span><span class="is-target">Thu 26<i class="mk-cursor"></i></span><span>Fri 27</span></div>
            <div class="mk-label">Choose a time</div>
            <div class="mk-slots"><span>2:00 pm</span><span class="is-on">3:30 pm</span><span>4:15 pm</span></div>
          </div>`
      },
      {
        url: 'calendar.example', top: 'Working · 4 of 5', bot: 'Creating the event', count: '4 of 5',
        html: mkBar('Calendar', `<span class="mk-pill">December 2026</span>`) + `
          <div class="mk-cal">
            <div class="mk-cal-head"><span>Mon</span><span>Tue</span><span>Wed</span><span>Thu</span><span>Fri</span></div>
            <div class="mk-cal-grid">
              ${[21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31].map((d) => `<span class="mk-day ${d === 26 ? 'is-on' : ''}"><em>${d}</em>${d === 26 ? '<b>Physio 3:30</b>' : ''}</span>`).join('')}
            </div>
          </div>`
      },
      {
        url: 'file:///Downloads', top: 'Working · 5 of 6', bot: 'Moving 3 files', count: '5 of 6',
        html: mkBar('Downloads', `<span class="mk-path">This PC &gt; Downloads</span>`) + `
          <div class="mk-files">
            <div class="mk-file is-sel">${svgIcon('file')}<span>invoice-0426.pdf</span><em>248 KB</em></div>
            <div class="mk-file is-sel">${svgIcon('file')}<span>invoice-0512.pdf</span><em>301 KB</em></div>
            <div class="mk-file is-sel">${svgIcon('file')}<span>receipt-0418.pdf</span><em>96 KB</em></div>
            <div class="mk-file is-target">${svgIcon('folder')}<span>Invoices</span><em>Folder</em><i class="mk-cursor"></i></div>
            <div class="mk-file">${svgIcon('file')}<span>holiday-photo.jpg</span><em>2.1 MB</em></div>
          </div>`
      },
      {
        url: 'settings://mouse', top: 'Guide mode · 1 of 3', bot: 'Pointing to Mouse & pointer', count: '1 of 3',
        html: mkBar('Settings', `<span class="mk-pill">Guide mode</span>`) + `
          <div class="mk-set">
            <div class="mk-set-list">
              <span>${svgIcon('settings')}System</span>
              <span>${svgIcon('eye')}Display</span>
              <span class="is-target">${svgIcon('cursor')}Mouse &amp; pointer<i class="mk-cursor"></i></span>
              <span>${svgIcon('keyboard')}Accessibility</span>
            </div>
            <div class="mk-guide">
              <b>${svgIcon('spark')}Pointer tolerance</b>
              <p>It lives under Mouse &amp; pointer. In Guide mode Skydrop points here and explains it aloud. It never clicks.</p>
            </div>
          </div>`
      },
      {
        url: 'chat.example/priya', top: 'Listening · 6 of 6', bot: 'Press Send', count: '6 of 6',
        html: mkBar('Messages', `<span class="mk-pill">Priya Nair</span>`) + `
          <div class="mk-chat">
            <div class="mk-bubble in">Thursday at 3:30 works for me.</div>
            <div class="mk-bubble out">Booked it. See you Thursday at 3:30.<i class="mk-caret"></i></div>
            <div class="mk-confirm"><span class="mk-num">3</span><b>Press Send</b><small>in 3 s</small><em>Cancel</em><em class="is-now">Now</em></div>
          </div>`
      }
    ];
    let ucIdx = 0;
    const paintUc = (i, preview) => {
      const s = ucScenes[i];
      if (!s) return;
      if (s.gm) {
        if (ucWindowEl) ucWindowEl.classList.remove('is-alt');
        if (ucScene) { ucScene.hidden = true; ucScene.innerHTML = ''; }
        if (ucPanelEl) ucPanelEl.classList.toggle('is-hover', !!preview);
      } else {
        if (ucWindowEl) ucWindowEl.classList.add('is-alt');
        if (ucPanelEl) ucPanelEl.classList.remove('is-hover');
        if (ucScene) { ucScene.innerHTML = s.html; ucScene.hidden = false; }
      }
      if (ucChipTop) ucChipTop.textContent = s.top;
      if (ucChipBot) ucChipBot.textContent = s.bot;
      if (ucCount) ucCount.textContent = s.count;
    };
    const selectUc = (i) => {
      const s = ucScenes[i];
      if (!s) return;
      ucIdx = i;
      ucItems.forEach((li, j) => {
        const on = j === i;
        li.classList.toggle('is-open', on);
        const btn = $('button', li);
        if (btn) btn.setAttribute('aria-expanded', String(on));
      });
      paintUc(i, false);
      const panel = ucPanelEl;
      if (panel) {
        panel.classList.remove('flash');
        void panel.offsetWidth;
        panel.classList.add('flash');
      }
    };
    ucItems.forEach((li, i) => {
      const btn = $('button', li);
      if (!btn) return;
      btn.addEventListener('click', () => selectUc(i));
      btn.addEventListener('mouseenter', () => paintUc(i, true));
      btn.addEventListener('focus', () => paintUc(i, true));
      li.addEventListener('mouseleave', () => paintUc(ucIdx, false));
      btn.addEventListener('blur', () => paintUc(ucIdx, false));
    });
    selectUc(0);
  }

  /* ---------- S08 scenario carousel ---------- */
  const accStage = $('#accStage');
  if (accStage) {
    const cards = $$('.acc-card', accStage);
    const dots = $$('.acc-dot');
    let accIdx = 0;
    const setAcc = (next) => {
      const total = cards.length;
      accIdx = ((next % total) + total) % total;
      const posClasses = ['is-active', 'pos-r1', 'pos-r2', 'is-hidden', 'pos-l2', 'pos-l1'];
      cards.forEach((card, j) => {
        const diff = (j - accIdx + total) % total;
        card.classList.remove(...posClasses);
        card.classList.add(posClasses[diff]);
        if (diff === 0) {
          card.removeAttribute('aria-hidden');
          card.removeAttribute('tabindex');
          card.removeAttribute('role');
        } else {
          card.setAttribute('aria-hidden', 'true');
        }
      });
      dots.forEach((dot, j) => {
        const on = j === accIdx;
        dot.classList.toggle('is-on', on);
        dot.setAttribute('aria-selected', String(on));
        dot.tabIndex = on ? 0 : -1;
      });
    };
    cards.forEach((card, j) => {
      card.addEventListener('click', () => {
        if (j !== accIdx) setAcc(j);
      });
      card.addEventListener('keydown', (e) => {
        if (j !== accIdx && (e.key === 'Enter' || e.key === ' ')) {
          e.preventDefault();
          setAcc(j);
        }
      });
    });
    dots.forEach((dot, j) => {
      dot.addEventListener('click', () => setAcc(j));
      dot.addEventListener('keydown', (e) => {
        if (e.key === 'ArrowRight') { e.preventDefault(); setAcc(accIdx + 1); dots[accIdx].focus(); }
        if (e.key === 'ArrowLeft') { e.preventDefault(); setAcc(accIdx - 1); dots[accIdx].focus(); }
        if (e.key === 'Home') { e.preventDefault(); setAcc(0); dots[0].focus(); }
        if (e.key === 'End') { e.preventDefault(); setAcc(dots.length - 1); dots[accIdx].focus(); }
      });
    });
    setAcc(0);
  }

  /* ---------- S11 FAQ accordion ---------- */
  const faqItems = $$('#faqList .faq-item');
  faqItems.forEach((item) => {
    const btn = $('button', item);
    const panel = $('.faq-a', item);
    if (!btn || !panel) return;
    const setOpen = (open, closeOthers) => {
      if (closeOthers && open) {
        faqItems.forEach((other) => {
          if (other === item) return;
          other.classList.remove('is-open');
          const ob = $('button', other);
          const op = $('.faq-a', other);
          if (ob) ob.setAttribute('aria-expanded', 'false');
          if (op) { op.inert = true; op.setAttribute('aria-hidden', 'true'); }
        });
      }
      item.classList.toggle('is-open', open);
      btn.setAttribute('aria-expanded', String(open));
      panel.inert = !open;
      if (open) panel.removeAttribute('aria-hidden'); else panel.setAttribute('aria-hidden', 'true');
    };
    // initialise inert / aria state from markup
    setOpen(item.classList.contains('is-open'), false);
    btn.addEventListener('click', () => {
      const willOpen = !item.classList.contains('is-open');
      if (willOpen) setOpen(true, true);
      else setOpen(false, false);
    });
  });

  /* ---------- S12 copy buttons ---------- */
  const copyButtons = $$('.copy-btn');
  copyButtons.forEach((btn) => {
    const label = $('span', btn);
    let resetTimer = null;
    const flash = (txt) => {
      if (label) label.textContent = txt;
      btn.classList.toggle('is-copied', txt === 'Copied');
      live.textContent = txt === 'Copied' ? 'Command copied to clipboard' : '';
      if (resetTimer) clearTimeout(resetTimer);
      resetTimer = setTimeout(() => {
        if (label) label.textContent = 'Copy';
        btn.classList.remove('is-copied');
        live.textContent = '';
      }, 1800);
    };
    const fallbackCopy = (text) => {
      const ta = document.createElement('textarea');
      ta.value = text;
      ta.setAttribute('readonly', '');
      ta.style.position = 'fixed';
      ta.style.top = '-1000px';
      ta.style.opacity = '0';
      document.body.appendChild(ta);
      ta.select();
      let ok = false;
      try { ok = document.execCommand('copy'); } catch (e) { ok = false; }
      ta.remove();
      return ok;
    };
    btn.addEventListener('click', async () => {
      const pre = document.getElementById(btn.dataset.copy);
      if (!pre) return;
      const text = pre.textContent.replace(/\r\n/g, '\n').trim();
      let ok = false;
      if (navigator.clipboard && window.isSecureContext) {
        try { await navigator.clipboard.writeText(text); ok = true; } catch (e) { ok = false; }
      }
      if (!ok) ok = fallbackCopy(text);
      if (ok) flash('Copied');
      else flash('Select text');
    });
  });

  /* ---------- S02 appearance: theme and accent ---------- */
  const rootEl = document.documentElement;
  const THEME_KEY = 'skydrop-theme';
  const ACCENT_KEY = 'skydrop-accent';
  const THEMES = ['light', 'dark', 'system'];
  const ACCENTS = ['orange', 'sky', 'green', 'purple', 'pink'];
  const darkQuery = window.matchMedia('(prefers-color-scheme: dark)');
  const stored = (key, allowed, fallback) => {
    try {
      const value = localStorage.getItem(key);
      return value && allowed.indexOf(value) !== -1 ? value : fallback;
    } catch (e) { return fallback; }
  };
  let themePref = stored(THEME_KEY, THEMES, 'system');
  let accentPref = stored(ACCENT_KEY, ACCENTS, 'sky');
  const themeMeta = document.querySelector('meta[name="theme-color"]');

  const applyLook = (message) => {
    const resolved = themePref === 'system' ? (darkQuery.matches ? 'dark' : 'light') : themePref;
    rootEl.setAttribute('data-theme', resolved);
    rootEl.setAttribute('data-theme-pref', themePref);
    rootEl.setAttribute('data-accent', accentPref);
    if (themeMeta) themeMeta.setAttribute('content', resolved === 'dark' ? '#07121f' : '#f8fafc');
    $$('[data-set-theme]').forEach((btn) => {
      btn.setAttribute('aria-pressed', String(btn.getAttribute('data-set-theme') === themePref));
    });
    $$('[data-set-accent]').forEach((btn) => {
      btn.setAttribute('aria-pressed', String(btn.getAttribute('data-set-accent') === accentPref));
    });
    if (message) live.textContent = message;
  };
  applyLook('');

  if (darkQuery.addEventListener) {
    darkQuery.addEventListener('change', () => {
      if (themePref === 'system') applyLook('');
    });
  }

  const lookBtn = $('#lookBtn');
  const lookPanel = $('#lookPanel');
  const lookClose = $('#lookClose');
  const saveLook = (key, value) => {
    try { localStorage.setItem(key, value); } catch (e) {}
  };
  const accentNames = { orange: 'Orange', sky: 'Sky', green: 'Green', purple: 'Purple', pink: 'Pink' };

  $$('[data-set-theme]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const next = btn.getAttribute('data-set-theme');
      themePref = THEMES.indexOf(next) !== -1 ? next : 'system';
      saveLook(THEME_KEY, themePref);
      applyLook('Theme set to ' + themePref);
    });
  });
  $$('[data-set-accent]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const next = btn.getAttribute('data-set-accent');
      accentPref = ACCENTS.indexOf(next) !== -1 ? next : 'sky';
      saveLook(ACCENT_KEY, accentPref);
      applyLook('Accent colour set to ' + (accentNames[accentPref] || accentPref));
    });
  });

  if (lookBtn && lookPanel) {
    const setLookOpen = (open, returnFocus) => {
      if (lookPanel.hidden === !open) return;
      lookPanel.hidden = !open;
      lookBtn.setAttribute('aria-expanded', String(open));
      if (open) {
        const first = $('[data-set-theme][aria-pressed="true"]', lookPanel) || $('button', lookPanel);
        if (first) first.focus();
      } else if (returnFocus) {
        lookBtn.focus();
      }
    };
    lookBtn.addEventListener('click', () => {
      const opening = lookPanel.hidden;
      if (opening) {
        const drawer = $('#navDrawer');
        const burger = $('.nav-burger');
        if (drawer && !drawer.hidden) {
          drawer.hidden = true;
          if (burger) burger.setAttribute('aria-expanded', 'false');
          const navEl = $('#nav');
          if (navEl) navEl.classList.remove('nav-open');
        }
      }
      setLookOpen(opening, false);
    });
    if (lookClose) lookClose.addEventListener('click', () => setLookOpen(false, true));
    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && !lookPanel.hidden) {
        setLookOpen(false, true);
        return;
      }
      if (e.key === 'Tab' && !lookPanel.hidden) {
        const items = $$('button', lookPanel).filter((el) => !el.disabled);
        if (!items.length) return;
        const first = items[0];
        const last = items[items.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
      }
    });
    document.addEventListener('click', (e) => {
      if (!lookPanel.hidden && !lookPanel.contains(e.target) && !lookBtn.contains(e.target)) {
        setLookOpen(false, false);
      }
    });
    const burgerBtn = $('.nav-burger');
    if (burgerBtn) {
      burgerBtn.addEventListener('click', () => {
        if (!lookPanel.hidden) setLookOpen(false, false);
      });
    }
  }
})();
