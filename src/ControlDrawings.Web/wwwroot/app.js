'use strict';
/* Control Drawings — หน้าเว็บสำหรับดูและดาวน์โหลดแบบจากคลังกลาง (อ่านอย่างเดียว) ไม่ใช้ไลบรารีจากอินเทอร์เน็ต */

const app = document.getElementById('app');
const state = { session: null, series: null, list: null, listPath: null, selectedPath: null, filter: '' };

// ---------- ทั่วไป ----------
const ICON = {
  home: '<path d="M3 11l9-7 9 7v9a1 1 0 0 1-1 1h-5v-6h-6v6H4a1 1 0 0 1-1-1z"/>',
  folder: '<path d="M3 6a1 1 0 0 1 1-1h5l2 2h9a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1z"/>',
  file: '<path d="M6 3h8l5 5v13H6z"/><path d="M14 3v5h5"/>',
  lock: '<rect x="5" y="11" width="14" height="10" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>',
  up: '<path d="M12 19V5M6 11l6-6 6 6"/>',
  refresh: '<path d="M20 12a8 8 0 1 1-2.3-5.7M20 4v5h-5"/>',
  download: '<path d="M12 4v11M7 10l5 5 5-5M5 20h14"/>',
  search: '<circle cx="11" cy="11" r="7"/><path d="M20 20l-3.5-3.5"/>',
  mail: '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3 7l9 6 9-6"/>',
  open: '<path d="M14 4h6v6M20 4l-9 9M19 14v6H4V5h6"/>',
};
const icon = (name, extra = '') =>
  `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" ${extra}>${ICON[name]}</svg>`;
const LOGO_DARK = '<svg viewBox="0 0 30 30" aria-hidden="true"><rect x="4" y="5" width="22" height="20" rx="3" fill="none" stroke="#faf9f5" stroke-width="1.6"/><path d="M8 20l5-6 4 4 5-7" fill="none" stroke="#cc785c" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>';
const LOGO_LIGHT = LOGO_DARK.replace('#faf9f5', '#141413');

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const fmtDate = (iso, withTime = true) => {
  const d = new Date(iso);
  if (isNaN(d)) return '';
  const opts = { day: 'numeric', month: 'short', year: '2-digit' };
  if (withTime) Object.assign(opts, { hour: '2-digit', minute: '2-digit' });
  return d.toLocaleString('th-TH', opts);
};
const fileUrl = (path, download) => `/api/file?path=${encodeURIComponent(path)}${download ? '&download=true' : ''}`;
const zipUrl = (path) => `/api/zip?path=${encodeURIComponent(path)}`;
const browseHash = (path, file) => '#/browse/' + encodeURIComponent(path || '') + (file ? '?f=' + encodeURIComponent(file) : '');

async function api(url, options = {}) {
  const headers = { 'X-Requested-With': 'control-drawings' };
  if (options.body) headers['Content-Type'] = 'application/json';
  const res = await fetch(url, { credentials: 'same-origin', ...options, headers });
  let data = null;
  try { data = await res.json(); } catch { /* ไม่มี body */ }
  if (!res.ok) {
    const err = new Error((data && data.error) || `เกิดข้อผิดพลาด (${res.status})`);
    err.status = res.status;
    throw err;
  }
  return data;
}

let toastTimer;
function toast(message) {
  const t = document.getElementById('toast');
  t.textContent = message;
  t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { t.hidden = true; }, 5000);
}

// ไฟล์ที่เปิดล่าสุด — เก็บในเบราว์เซอร์นี้
const RECENT_KEY = 'cd_recent';
function loadRecent() { try { return JSON.parse(localStorage.getItem(RECENT_KEY)) || []; } catch { return []; } }
function addRecent(item) {
  try {
    const list = loadRecent().filter((r) => r.path !== item.path);
    list.unshift({ name: item.name, path: item.path, at: new Date().toISOString() });
    localStorage.setItem(RECENT_KEY, JSON.stringify(list.slice(0, 8)));
  } catch { /* ไม่มีที่เก็บก็ใช้งานต่อได้ */ }
}
const parentOf = (path) => path.includes('/') ? path.slice(0, path.lastIndexOf('/')) : '';

function browserName() {
  const ua = navigator.userAgent;
  if (/Edg\//.test(ua)) return 'Microsoft Edge';
  if (/Chrome\//.test(ua)) return 'Google Chrome';
  if (/Firefox\//.test(ua)) return 'Firefox';
  return 'เบราว์เซอร์อื่น';
}

// ---------- เส้นทาง ----------
function route() {
  const h = location.hash.replace(/^#/, '');
  if (h.startsWith('/admin')) return { name: 'admin' };
  if (h.startsWith('/browse/') || h === '/browse') {
    const [p, q] = h.slice('/browse/'.length).split('?');
    const f = new URLSearchParams(q || '').get('f');
    return { name: 'browse', path: decodeURIComponent(p || ''), file: f };
  }
  return { name: 'home' };
}

async function render() {
  try {
    if (!state.session) state.session = await api('/api/session');
  } catch (e) {
    app.innerHTML = statusPage('เปิดเซิร์ฟเวอร์ Control Drawings ไม่ได้', 'ตรวจว่าเครื่องต่อเครือข่ายของบริษัทอยู่ แล้วลองใหม่ — ถ้ายังไม่ได้ ให้ติดต่อผู้เขียนโปรแกรม', false);
    return;
  }
  const s = state.session;
  const r = route();
  if (r.name === 'admin') return renderAdmin();
  if (!s.registered && !s.isAdmin) { app.innerHTML = statusPage(); return; }
  if (!s.libraryAvailable) {
    app.innerHTML = statusPage('เปิดคลังแบบไม่ได้', 'เซิร์ฟเวอร์ยังเชื่อมต่อโฟลเดอร์กลางไม่ได้ — กรุณาติดต่อผู้เขียนโปรแกรม', false);
    return;
  }
  if (r.name === 'browse') return renderBrowse(r.path, r.file);
  return renderHome();
}

window.addEventListener('hashchange', render);
// ปุ่ม "ลองอีกครั้ง" ในหน้าแจ้งเตือน (CSP ไม่อนุญาต onclick ใน HTML)
app.addEventListener('click', (e) => {
  if (e.target.closest('[data-retry]')) { state.session = null; state.series = null; render(); }
});
document.addEventListener('keydown', (e) => {
  if (e.ctrlKey && e.shiftKey && (e.key === 'A' || e.key === 'a')) {
    e.preventDefault();
    location.hash = '#/admin';
  }
});

// ---------- ยังไม่ได้ Login ----------
function statusPage(title = 'ยังไม่ได้ Login เข้าระบบ',
  message = 'เบราว์เซอร์ของเครื่องนี้ยังไม่ได้ลงทะเบียนเข้าใช้คลังแบบ กรุณาติดต่อผู้เขียนโปรแกรม เพื่อเข้ามาตั้งค่าให้ครั้งเดียว หลังจากนั้นเปิดใช้งานได้ทันทีทุกครั้ง',
  notLoggedIn = true) {
  const s = state.session || {};
  const email = s.authorEmail || 'premwit@daihen.co.th';
  const subject = `[Control Drawings] ${notLoggedIn ? 'ขอลงทะเบียนเครื่อง' : 'ใช้งานไม่ได้'} (IP ${s.clientIp || '-'})`;
  const body = `เรียน ผู้เขียนโปรแกรม\n\n${notLoggedIn ? 'เครื่องนี้ยังไม่ได้ Login เข้าระบบ Control Drawings รบกวนตั้งค่าให้ด้วยครับ/ค่ะ' : title + ' — ' + message}\n\nIP: ${s.clientIp || '-'}\nเบราว์เซอร์: ${browserName()}\nเวลา: ${new Date().toLocaleString('th-TH')}\n`;
  const mailto = `mailto:${email}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}`;
  return `
  <main class="page-center">
    <div class="brand-light">${LOGO_LIGHT}<span>Control Drawings</span></div>
    <section class="sheet" aria-labelledby="st-title">
      <div class="lock">${icon('lock')}</div>
      <div>
        <h1 id="st-title" class="display">${esc(title)}</h1>
        <p style="margin:8px 0 0;font-size:15px">${esc(message)}</p>
      </div>
      <div class="boxes">
        <div class="box cream">
          <div class="box-label">ผู้เขียนโปรแกรม</div>
          <strong style="overflow-wrap:anywhere">${esc(email)}</strong>
          <div>กดปุ่มด้านล่างเพื่อส่งอีเมลแจ้งพร้อมข้อมูลเครื่องนี้</div>
        </div>
        <div class="box">
          <div class="box-label">แจ้งข้อมูลนี้ให้ผู้เขียนโปรแกรม</div>
          <div>IP เครื่องนี้: <strong>${esc(s.clientIp || '-')}</strong></div>
          <div>เบราว์เซอร์: <strong>${esc(browserName())}</strong></div>
        </div>
      </div>
      <div class="actions">
        <a class="btn btn-primary btn-block" href="${esc(mailto)}">${icon('mail')}แจ้งผู้เขียนโปรแกรมทางอีเมล</a>
        <button class="btn btn-secondary btn-block" type="button" data-retry>ลองอีกครั้ง</button>
      </div>
    </section>
    <a class="small muted" href="#/admin">สำหรับผู้เขียนโปรแกรม: ลงทะเบียนเครื่องนี้ (Ctrl + Shift + A)</a>
  </main>`;
}

// ---------- โครงหน้าจอหลัก ----------
function shell(content, active) {
  const series = state.series || [];
  return `
  <div class="shell">
    <nav class="side" aria-label="เมนูหลัก">
      <a class="brand" href="#/">${LOGO_DARK}<span><span class="brand-name">Control Drawings</span><br><span class="brand-sub">คลังแบบกลางของบริษัท</span></span></a>
      <a class="nav ${active === 'home' ? 'active' : ''}" href="#/">${icon('home')}หน้าแรก</a>
      <a class="nav ${active === 'browse' ? 'active' : ''}" href="${browseHash('')}">${icon('folder')}โปรเจกต์ทั้งหมด</a>
      <div class="side-label">กลุ่มโปรเจกต์</div>
      <div class="series-nav">
        ${series.map((s) => `<a class="nav" href="${browseHash(s.path)}"><span>${esc(s.code)}</span><span class="nav-count">${s.projectCount}</span></a>`).join('')}
      </div>
      <div class="side-status">
        <div class="ok"><span class="dot"></span>เชื่อมต่อคลังแบบแล้ว</div>
        <div>${esc(state.session.registered ? 'เครื่อง: ' + state.session.deviceName : 'โหมดผู้เขียนโปรแกรม')}</div>
        <div style="display:flex;align-items:center;gap:6px">${icon('lock', 'width="12" height="12"')}อ่านและดาวน์โหลดได้เท่านั้น</div>
      </div>
    </nav>
    <main class="main" id="main">${content}</main>
  </div>`;
}

async function loadSeries() {
  if (!state.series) state.series = await api('/api/series');
  return state.series;
}

// ---------- หน้าแรก ----------
async function renderHome() {
  app.innerHTML = shell('<div class="loading" style="min-height:40vh"><span class="spinner"></span></div>', 'home');
  let series;
  try {
    series = await loadSeries();
  } catch (e) {
    app.innerHTML = shell(`<p class="error-text">${esc(e.message)}</p>`, 'home');
    return;
  }
  const recent = loadRecent();
  app.innerHTML = shell(`
    <header>
      <h1 class="display">คลังแบบ Control Drawing</h1>
      <p class="muted" style="margin:6px 0 0">เลือกกลุ่มโปรเจกต์เพื่อดูและดาวน์โหลดแบบ — ไฟล์ในคลังกลางเปิดดูได้อย่างเดียว แก้ไขหรือลบไม่ได้</p>
    </header>
    <section aria-labelledby="series-h" style="display:flex;flex-direction:column;gap:12px">
      <div style="display:flex;justify-content:space-between;align-items:baseline">
        <h2 id="series-h" class="section">กลุ่มโปรเจกต์</h2>
        <a class="small" href="${browseHash('')}">ดูโฟลเดอร์ทั้งหมด →</a>
      </div>
      <div class="cards">
        ${series.map((s) => `
          <a class="series-card" href="${browseHash(s.path)}" title="${esc(s.name)}">
            <span class="top"><span class="code">${esc(s.code)}</span>${icon('folder')}</span>
            <span class="small">${s.projectCount} โปรเจกต์</span>
            <span class="small muted">อัปเดต ${esc(fmtDate(s.modified, false))}</span>
          </a>`).join('') || '<p class="muted">ยังไม่มีโฟลเดอร์ในคลังแบบ</p>'}
      </div>
    </section>
    ${recent.length ? `
    <section class="panel" aria-labelledby="recent-h">
      <h2 id="recent-h" class="section" style="margin-bottom:6px">เปิดล่าสุดในเครื่องนี้</h2>
      ${recent.map((r) => `
        <a class="row-link" href="${browseHash(parentOf(r.path), r.path)}">
          ${icon('file')}<span class="name">${esc(r.name)}</span><span class="small muted">${esc(fmtDate(r.at))}</span>
        </a>`).join('')}
    </section>` : ''}
  `, 'home');
}

// ---------- หน้าดูไฟล์ ----------
async function renderBrowse(path, file) {
  if (state.listPath !== path) {
    app.innerHTML = shell('<div class="loading" style="min-height:40vh"><span class="spinner"></span></div>', 'browse');
    try {
      loadSeries().catch(() => {});
      state.list = await api(`/api/list?path=${encodeURIComponent(path)}`);
      state.listPath = path;
      state.filter = '';
    } catch (e) {
      state.list = null;
      state.listPath = null;
      app.innerHTML = shell(`
        <a class="small" href="${browseHash(parentOf(path))}">← กลับ</a>
        <p class="error-text">${esc(e.message)}</p>`, 'browse');
      return;
    }
  }
  state.selectedPath = file || null;
  const list = state.list;
  const folders = list.items.filter((i) => i.isFolder).length;
  app.innerHTML = shell(`
    <div class="toolbar">
      <button class="icon-btn" type="button" id="up" title="ขึ้นไปหนึ่งระดับ" aria-label="ขึ้นไปหนึ่งระดับ" ${list.path ? '' : 'disabled'}>${icon('up')}</button>
      <nav class="crumbs" aria-label="ตำแหน่งโฟลเดอร์">
        ${list.crumbs.map((c, i) => i === list.crumbs.length - 1
          ? `<span class="current">${esc(c.name)}</span>`
          : `<a href="${browseHash(c.path)}">${esc(c.name)}</a><span aria-hidden="true">›</span>`).join('')}
      </nav>
      <label class="search" style="flex:0 1 280px">
        <span class="sr-only">ค้นหาในโฟลเดอร์นี้</span>
        ${icon('search')}<input class="input" id="filter" type="search" placeholder="ค้นหาในโฟลเดอร์นี้" value="${esc(state.filter)}">
      </label>
    </div>
    <div class="title-row">
      <h1 class="display">${esc(list.name)}</h1>
      <span class="small muted">${folders} โฟลเดอร์ · ${list.items.length - folders} ไฟล์</span>
      <span class="pill">${icon('lock')}อ่านและดาวน์โหลดได้เท่านั้น</span>
      <span class="title-actions">
        <button class="btn btn-secondary btn-sm" type="button" id="refresh">${icon('refresh')}โหลดใหม่</button>
        <a class="btn btn-secondary btn-sm" href="${zipUrl(list.path)}" download>${icon('download')}ดาวน์โหลดทั้งโฟลเดอร์</a>
      </span>
    </div>
    <div class="split">
      <section class="files" aria-label="รายการไฟล์">
        <div class="files-head" aria-hidden="true"><span></span><span>ชื่อ</span><span class="date">แก้ไขล่าสุด</span><span class="size">ขนาด</span></div>
        <div class="file-list" id="file-list" role="listbox" aria-label="ไฟล์และโฟลเดอร์"></div>
      </section>
      <section class="preview" id="preview" aria-label="ตัวอย่างไฟล์"></section>
    </div>
  `, 'browse');

  document.getElementById('up').onclick = () => { location.hash = browseHash(parentOf(list.path)); };
  document.getElementById('refresh').onclick = () => { state.listPath = null; render(); };
  const filter = document.getElementById('filter');
  filter.oninput = () => { state.filter = filter.value; renderFileList(); };
  renderFileList();
  renderPreview();
}

function renderFileList() {
  const box = document.getElementById('file-list');
  const f = state.filter.trim().toLowerCase();
  const items = state.list.items.filter((i) => !f || i.name.toLowerCase().includes(f));
  if (!items.length) {
    box.innerHTML = `<div class="empty">${state.list.items.length ? 'ไม่พบชื่อที่ค้นหาในโฟลเดอร์นี้' : 'ไม่มีไฟล์ในโฟลเดอร์นี้'}</div>`;
    return;
  }
  box.innerHTML = items.map((i) => `
    <button class="file-row" type="button" role="option" data-path="${esc(i.path)}" aria-selected="${i.path === state.selectedPath}" title="${esc(i.name)}">
      <span class="kind kind-${esc(i.kind)}">${i.isFolder ? icon('folder') : esc(i.extension.slice(0, 4) || 'FILE')}</span>
      <span class="name">${esc(i.name)}</span>
      <span class="date">${esc(fmtDate(i.modified))}</span>
      <span class="size">${esc(i.sizeText)}</span>
    </button>`).join('');
  box.querySelectorAll('.file-row').forEach((row) => {
    const item = state.list.items.find((i) => i.path === row.dataset.path);
    row.onclick = () => (item.isFolder ? (location.hash = browseHash(item.path)) : select(item));
    row.ondblclick = () => { if (!item.isFolder) window.open(item.canPreview ? fileUrl(item.path) : fileUrl(item.path, true), '_blank', 'noopener'); };
    row.onkeydown = (e) => {
      if (e.key === 'Backspace' && state.list.path) { e.preventDefault(); location.hash = browseHash(parentOf(state.list.path)); }
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault();
        const next = e.key === 'ArrowDown' ? row.nextElementSibling : row.previousElementSibling;
        if (next) next.focus();
      }
    };
  });
}

function select(item) {
  state.selectedPath = item.path;
  history.replaceState(null, '', browseHash(state.list.path, item.path));
  document.querySelectorAll('.file-row').forEach((r) => r.setAttribute('aria-selected', String(r.dataset.path === item.path)));
  renderPreview();
}

function renderPreview() {
  const pane = document.getElementById('preview');
  const item = state.list.items.find((i) => i.path === state.selectedPath && !i.isFolder);
  if (!item) {
    pane.innerHTML = `
      <div class="preview-bar"><div class="info"><div class="pname">เลือกไฟล์เพื่อดูตัวอย่าง</div></div></div>
      <div class="preview-body"><p class="preview-msg">คลิกไฟล์ทางซ้ายเพื่อดูตัวอย่าง PDF หรือดาวน์โหลด<br>ดับเบิลคลิกเพื่อเปิดในแท็บใหม่</p></div>`;
    return;
  }
  addRecent(item);
  pane.innerHTML = `
    <div class="preview-bar">
      <div class="info">
        <div class="pname">${esc(item.name)}</div>
        <div class="pmeta">${esc(item.extension)} · ${esc(item.sizeText)} · แก้ไขล่าสุด ${esc(fmtDate(item.modified))}</div>
      </div>
      ${item.canPreview ? `<a class="btn btn-dark" href="${fileUrl(item.path)}" target="_blank" rel="noopener">${icon('open')}เปิดในแท็บใหม่</a>` : ''}
      <a class="btn btn-primary btn-sm" href="${fileUrl(item.path, true)}" download>${icon('download')}ดาวน์โหลด</a>
    </div>
    <div class="preview-body">
      ${item.canPreview
        ? `<iframe src="${fileUrl(item.path)}" title="ตัวอย่าง ${esc(item.name)}"></iframe>`
        : `<p class="preview-msg">ไฟล์ ${esc(item.extension)} ดูตัวอย่างในเบราว์เซอร์ไม่ได้ — กด "ดาวน์โหลด" แล้วเปิดด้วยโปรแกรมในเครื่อง</p>`}
    </div>
    <div class="preview-note">ไฟล์ที่ดาวน์โหลดเป็นสำเนา แก้ไขในเครื่องตัวเองได้โดยไม่กระทบไฟล์ต้นฉบับ</div>`;
}

// ---------- ผู้เขียนโปรแกรม ----------
async function renderAdmin() {
  const s = state.session;
  if (!s.isAdmin) {
    app.innerHTML = `
    <main class="page-center">
      <div class="brand-light">${LOGO_LIGHT}<span>Control Drawings</span></div>
      <form class="sheet" id="login" style="max-width:420px">
        <span class="badge-admin">ผู้เขียนโปรแกรมเท่านั้น</span>
        <h1 class="display">เข้าสู่หน้าผู้ดูแล</h1>
        <label class="field">รหัสผ่านผู้เขียนโปรแกรม
          <input class="input" type="password" id="pw" autocomplete="current-password" required>
        </label>
        <p class="error-text small" id="login-error" role="alert"></p>
        <button class="btn btn-primary btn-block" type="submit">เข้าสู่ระบบ</button>
        <a class="small" href="#/">← กลับ</a>
      </form>
    </main>`;
    const pw = document.getElementById('pw');
    pw.focus();
    document.getElementById('login').onsubmit = async (e) => {
      e.preventDefault();
      try {
        await api('/api/admin/login', { method: 'POST', body: JSON.stringify({ password: pw.value }) });
        state.session = null;
        render();
      } catch (err) {
        document.getElementById('login-error').textContent = err.message;
      }
    };
    return;
  }

  let devices = [];
  try { devices = await api('/api/admin/devices'); } catch (e) { toast(e.message); }
  app.innerHTML = `
  <main class="page-center" style="justify-content:flex-start">
    <div class="brand-light">${LOGO_LIGHT}<span>Control Drawings</span></div>
    <section class="sheet wide">
      <div style="display:flex;flex-wrap:wrap;gap:10px;align-items:center">
        <span class="badge-admin">ผู้เขียนโปรแกรมเท่านั้น</span>
        <span style="margin-left:auto;display:flex;gap:8px">
          <a class="btn btn-secondary btn-sm" href="#/">ไปหน้าแรก</a>
          <button class="btn btn-secondary btn-sm" type="button" id="logout">ออกจากระบบผู้ดูแล</button>
        </span>
      </div>
      <h1 class="display">ลงทะเบียนเครื่อง</h1>
      ${s.registered
        ? `<div class="box cream">เบราว์เซอร์นี้ลงทะเบียนแล้วในชื่อ <strong>${esc(s.deviceName)}</strong> — ผู้ใช้เปิดคลังแบบได้ทันที</div>`
        : `<form id="register" style="display:flex;flex-direction:column;gap:12px">
            <p style="margin:0">ตั้งชื่อเครื่องนี้ แล้วกดลงทะเบียน — <strong>เบราว์เซอร์นี้</strong>จะเปิดคลังแบบได้ทันทีและจำไว้ตลอด (IP ปัจจุบัน ${esc(s.clientIp)})</p>
            <label class="field">ชื่อเครื่อง (เช่น ชื่อคอมพิวเตอร์ หรือ ชื่อผู้ใช้ + แผนก)
              <input class="input" id="dev-name" maxlength="80" required placeholder="เช่น PC-ENG-014 สมชาย">
            </label>
            <p class="error-text small" id="reg-error" role="alert"></p>
            <button class="btn btn-primary" type="submit" style="align-self:flex-start">ลงทะเบียนเบราว์เซอร์นี้</button>
          </form>`}
      <div class="warn">
        <span>การลงทะเบียนผูกกับ<strong>เบราว์เซอร์</strong>ของเครื่อง ถ้าผู้ใช้ล้างข้อมูลเบราว์เซอร์ (cookies) หรือเปลี่ยนไปใช้เบราว์เซอร์อื่น จะต้องลงทะเบียนใหม่ — ลบรายการเดิมด้านล่างได้</span>
      </div>
      <h2 class="section">เครื่องที่ลงทะเบียนแล้ว (${devices.length})</h2>
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>ชื่อเครื่อง</th><th>ลงทะเบียนเมื่อ</th><th>ใช้งานล่าสุด</th><th>IP ตอนลงทะเบียน</th><th></th></tr></thead>
          <tbody>
            ${devices.map((d) => `
              <tr>
                <td><strong style="color:var(--ink)">${esc(d.name)}</strong>${d.isThisBrowser ? '<span class="tag">เบราว์เซอร์นี้</span>' : ''}</td>
                <td>${esc(fmtDate(d.created))}</td>
                <td>${esc(fmtDate(d.lastSeen))}</td>
                <td>${esc(d.createdFromIp)}</td>
                <td style="text-align:right"><button class="link-btn" type="button" data-revoke="${esc(d.id)}" data-name="${esc(d.name)}">ยกเลิก</button></td>
              </tr>`).join('') || '<tr><td colspan="5" class="muted">ยังไม่มีเครื่องที่ลงทะเบียน</td></tr>'}
          </tbody>
        </table>
      </div>
    </section>
  </main>`;

  document.getElementById('logout').onclick = async () => {
    await api('/api/admin/logout', { method: 'POST', body: '{}' }).catch(() => {});
    state.session = null;
    location.hash = '#/';
    render();
  };
  const reg = document.getElementById('register');
  if (reg) {
    document.getElementById('dev-name').focus();
    reg.onsubmit = async (e) => {
      e.preventDefault();
      try {
        const r = await api('/api/admin/register', { method: 'POST', body: JSON.stringify({ name: document.getElementById('dev-name').value }) });
        state.session = null;
        toast(`ลงทะเบียน "${r.name}" แล้ว`);
        render();
      } catch (err) {
        document.getElementById('reg-error').textContent = err.message;
      }
    };
  }
  document.querySelectorAll('[data-revoke]').forEach((b) => {
    b.onclick = async () => {
      if (!confirm(`ยกเลิกการลงทะเบียน "${b.dataset.name}"?\nเครื่องนั้นจะเปิดคลังแบบไม่ได้จนกว่าจะลงทะเบียนใหม่`)) return;
      try {
        await api(`/api/admin/devices/${encodeURIComponent(b.dataset.revoke)}`, { method: 'DELETE' });
        state.session = null;
        toast('ยกเลิกแล้ว');
        render();
      } catch (err) { toast(err.message); }
    };
  });
}

render();
