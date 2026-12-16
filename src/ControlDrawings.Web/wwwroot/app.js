'use strict';
/* Control Drawings — อ่านโฟลเดอร์กลาง: สแกนโฟลเดอร์ย่อยและไฟล์ ค้นหา ดู และดาวน์โหลด (อ่านอย่างเดียว) */

const app = document.getElementById('app');
const state = { session: null, list: null, listPath: null, selectedPath: null, filter: '', query: '', results: null };

// ---------- ทั่วไป ----------
const ICON = {
  folder: '<path d="M3 6a1 1 0 0 1 1-1h5l2 2h9a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1z"/>',
  lock: '<rect x="5" y="11" width="14" height="10" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>',
  up: '<path d="M12 19V5M6 11l6-6 6 6"/>',
  refresh: '<path d="M20 12a8 8 0 1 1-2.3-5.7M20 4v5h-5"/>',
  download: '<path d="M12 4v11M7 10l5 5 5-5M5 20h14"/>',
  search: '<circle cx="11" cy="11" r="7"/><path d="M20 20l-3.5-3.5"/>',
  mail: '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3 7l9 6 9-6"/>',
  open: '<path d="M14 4h6v6M20 4l-9 9M19 14v6H4V5h6"/>',
  plug: '<path d="M9 2v6M15 2v6M6 8h12v4a6 6 0 0 1-12 0zM12 18v4"/>',
};
const icon = (name) =>
  `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${ICON[name]}</svg>`;
const LOGO = (ink) => `<svg viewBox="0 0 30 30" aria-hidden="true"><rect x="4" y="5" width="22" height="20" rx="3" fill="none" stroke="${ink}" stroke-width="1.6"/><path d="M8 20l5-6 4 4 5-7" fill="none" stroke="#cc785c" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>`;

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const fmtDate = (iso) => {
  const d = new Date(iso);
  return isNaN(d) ? '' : d.toLocaleString('th-TH', { day: 'numeric', month: 'short', year: '2-digit', hour: '2-digit', minute: '2-digit' });
};
const fileUrl = (path, download) => `/api/file?path=${encodeURIComponent(path)}${download ? '&download=true' : ''}`;
const zipUrl = (path) => `/api/zip?path=${encodeURIComponent(path)}`;
const browseHash = (path, file) => '#/browse/' + encodeURIComponent(path || '') + (file ? '?f=' + encodeURIComponent(file) : '');
const parentOf = (path) => (path.includes('/') ? path.slice(0, path.lastIndexOf('/')) : '');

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
const post = (url, body) => api(url, { method: 'POST', body: JSON.stringify(body || {}) });

let toastTimer;
function toast(message) {
  const t = document.getElementById('toast');
  t.textContent = message;
  t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { t.hidden = true; }, 5000);
}

function scanText(scan) {
  if (!scan) return '';
  if (scan.isScanning && !scan.scannedAt) return 'กำลังสแกนโฟลเดอร์…';
  if (!scan.scannedAt) return 'ยังไม่ได้สแกน';
  return `สแกนแล้ว ${scan.files.toLocaleString()} ไฟล์ · ${scan.folders.toLocaleString()} โฟลเดอร์ · ${fmtDate(scan.scannedAt)}`;
}

// ---------- เส้นทาง ----------
function route() {
  const h = location.hash.replace(/^#/, '');
  if (h.startsWith('/admin')) return { name: 'admin' };
  if (h.startsWith('/search')) return { name: 'search', q: new URLSearchParams(h.split('?')[1] || '').get('q') || '' };
  if (h.startsWith('/browse/')) {
    const [p, q] = h.slice('/browse/'.length).split('?');
    return { name: 'browse', path: decodeURIComponent(p || ''), file: new URLSearchParams(q || '').get('f') };
  }
  return { name: 'browse', path: '', file: null };
}

async function render() {
  try {
    if (!state.session) state.session = await api('/api/session');
  } catch {
    app.innerHTML = page(`<h1 class="display">เปิดเซิร์ฟเวอร์ Control Drawings ไม่ได้</h1>
      <p>ตรวจว่าเครื่องต่อเครือข่ายของบริษัทอยู่ แล้วลองใหม่ — ถ้ายังไม่ได้ ให้ติดต่อผู้เขียนโปรแกรม</p>
      <button class="btn btn-secondary" type="button" data-retry>ลองอีกครั้ง</button>`);
    return;
  }
  const s = state.session;
  const r = route();
  if (r.name === 'admin') return renderAdmin();
  const canRead = s.user || s.isAdmin;
  if (!s.viewerConfigured || !s.folderReady) {
    if (!s.isAdmin) return renderNotReady();
  }
  if (!canRead) return renderLogin();
  if (r.name === 'search') return renderSearch(r.q);
  return renderBrowse(r.path, r.file);
}

window.addEventListener('hashchange', render);
app.addEventListener('click', (e) => {
  if (e.target.closest('[data-retry]')) { state.session = null; render(); }
});
document.addEventListener('keydown', (e) => {
  if (e.ctrlKey && e.shiftKey && (e.key === 'A' || e.key === 'a')) {
    e.preventDefault();
    location.hash = '#/admin';
  }
});

// ---------- หน้าเต็ม (เชื่อมต่อ / ยังไม่พร้อม) ----------
function page(inner, wide) {
  return `<main class="page-center">
    <div class="brand-light">${LOGO('#141413')}<span>Control Drawings</span></div>
    <section class="sheet${wide ? ' wide' : ''}">${inner}</section>
    <a class="small muted" href="#/admin">สำหรับผู้เขียนโปรแกรม: ตั้งค่า (Ctrl + Shift + A)</a>
  </main>`;
}

function contactBox() {
  const s = state.session;
  const subject = `[Control Drawings] ขอ User/Password เข้าระบบ (IP ${s.clientIp})`;
  const body = `เรียน ผู้เขียนโปรแกรม\n\nเครื่องนี้ยังไม่ได้เชื่อมต่อกับ ${s.sharePath} รบกวนแจ้ง User/Password ด้วยครับ/ค่ะ\n\nIP: ${s.clientIp}\nเวลา: ${new Date().toLocaleString('th-TH')}\n`;
  return `<div class="box cream">
    <div class="box-label">ไม่มี User/Password? ติดต่อผู้เขียนโปรแกรม</div>
    <a href="mailto:${esc(s.authorEmail)}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}"
       style="display:inline-flex;align-items:center;gap:6px;font-weight:500">${icon('mail')}${esc(s.authorEmail)}</a>
  </div>`;
}

function renderLogin() {
  const s = state.session;
  app.innerHTML = page(`
    <div class="lock">${icon('plug')}</div>
    <div>
      <h1 class="display">ยังไม่ได้เชื่อมต่อกับโฟลเดอร์กลาง</h1>
      <p style="margin:8px 0 0;font-size:15px">เครื่องนี้ยังไม่ได้เชื่อมต่อกับ <strong style="color:var(--ink)">${esc(s.sharePath)}</strong> กรุณาใส่ User และ Password เพื่อเชื่อมต่อ — ใส่ครั้งเดียว เครื่องนี้จะจำไว้</p>
    </div>
    <form id="login" class="login-form">
      <label class="field">User<input class="input" id="user" autocomplete="username" required></label>
      <label class="field">Password<input class="input" id="pass" type="password" autocomplete="current-password" required></label>
      <p class="error-text small" id="login-error" role="alert"></p>
      <button class="btn btn-primary btn-block" type="submit">เชื่อมต่อ</button>
    </form>
    ${contactBox()}`);
  const user = document.getElementById('user');
  user.focus();
  document.getElementById('login').onsubmit = async (e) => {
    e.preventDefault();
    try {
      await post('/api/login', { user: user.value, password: document.getElementById('pass').value });
      state.session = null;
      render();
    } catch (err) {
      document.getElementById('login-error').textContent = err.message;
    }
  };
}

function renderNotReady() {
  app.innerHTML = page(`
    <div class="lock">${icon('lock')}</div>
    <h1 class="display">ระบบยังไม่พร้อมใช้งาน</h1>
    <p style="margin:0">ผู้เขียนโปรแกรมยังไม่ได้เลือกโฟลเดอร์กลาง หรือเซิร์ฟเวอร์เปิดโฟลเดอร์ไม่ได้ กรุณาติดต่อผู้เขียนโปรแกรม</p>
    ${contactBox()}
    <button class="btn btn-secondary" type="button" data-retry>ลองอีกครั้ง</button>`);
}

// ---------- หน้าหลัก ----------
function shell(content) {
  const s = state.session;
  return `
  <header class="topbar">
    <a class="brand" href="#/">${LOGO('#faf9f5')}<span class="brand-name">Control Drawings</span></a>
    <span class="folder-chip" title="โฟลเดอร์กลาง">${icon('folder')}<span>${esc(s.folderPath || '')}</span></span>
    <span class="topbar-right">
      <span class="scan-status" id="scan-status">${esc(scanText(s.scan))}</span>
      <button class="btn btn-dark" type="button" id="rescan" title="สแกนโฟลเดอร์กลางใหม่">${icon('refresh')}สแกนใหม่</button>
      <button class="btn btn-dark" type="button" id="logout">ออกจากระบบ</button>
    </span>
  </header>
  <main class="main">
    <form class="search big" id="search-form" role="search">
      <span class="sr-only">ค้นหาทุกไฟล์ในโฟลเดอร์กลาง</span>
      ${icon('search')}<input class="input" id="q" type="search" autocomplete="off" placeholder="ค้นหาทุกไฟล์และโฟลเดอร์ เช่น EDP0009, wiring" value="${esc(state.query)}">
    </form>
    ${content}
  </main>`;
}

function bindShell() {
  document.getElementById('rescan').onclick = async (e) => {
    e.currentTarget.disabled = true;
    document.getElementById('scan-status').textContent = 'กำลังสแกนโฟลเดอร์…';
    try {
      const scan = await post('/api/scan');
      state.session.scan = scan;
      state.listPath = null;
      toast(scanText(scan));
      render();
    } catch (err) { toast(err.message); }
  };
  document.getElementById('logout').onclick = async () => {
    await post('/api/logout').catch(() => {});
    if (state.session.isAdmin) await post('/api/admin/logout').catch(() => {});
    state.session = null;
    location.hash = '#/';
    render();
  };
  const q = document.getElementById('q');
  document.getElementById('search-form').onsubmit = (e) => e.preventDefault();
  let timer;
  q.oninput = () => {
    clearTimeout(timer);
    timer = setTimeout(() => {
      state.query = q.value;
      location.hash = q.value.trim() ? '#/search?q=' + encodeURIComponent(q.value) : '#/';
    }, 250);
  };
}

function kindBadge(i) {
  return `<span class="kind kind-${esc(i.kind)}">${i.isFolder ? icon('folder') : esc(i.extension.slice(0, 4) || 'FILE')}</span>`;
}

// ---------- ค้นหาทุกไฟล์ ----------
async function renderSearch(q) {
  state.query = q;
  let data;
  try {
    data = await api('/api/search?q=' + encodeURIComponent(q));
  } catch (err) {
    if (err.status === 401) { state.session = null; return render(); }
    app.innerHTML = shell(`<p class="error-text">${esc(err.message)}</p>`);
    bindShell();
    return;
  }
  state.results = data.items;
  app.innerHTML = shell(`
    <div class="title-row">
      <h1 class="display">ผลการค้นหา “${esc(q)}”</h1>
      <span class="small muted">${data.items.length >= 200 ? 'แสดง 200 รายการแรก' : data.items.length + ' รายการ'}</span>
    </div>
    <div class="split">
      <section class="files" aria-label="ผลการค้นหา">
        <div class="files-head" aria-hidden="true"><span></span><span>ชื่อ / ตำแหน่ง</span><span class="date">แก้ไขล่าสุด</span><span class="size">ขนาด</span></div>
        <div class="file-list" id="file-list">
          ${data.items.map((i) => `
            <button class="file-row" type="button" data-path="${esc(i.path)}" title="${esc(i.path)}">
              ${kindBadge(i)}
              <span class="name">${esc(i.name)}<span class="where">${esc(parentOf(i.path) || state.session.folderName)}</span></span>
              <span class="date">${esc(fmtDate(i.modified))}</span>
              <span class="size">${esc(i.sizeText)}</span>
            </button>`).join('') || `<div class="empty">ไม่พบ “${esc(q)}” ในโฟลเดอร์กลาง<br><span class="small">ถ้าเพิ่งเพิ่มไฟล์ ให้กด “สแกนใหม่”</span></div>`}
        </div>
      </section>
      <section class="preview" id="preview" aria-label="ตัวอย่างไฟล์"></section>
    </div>`);
  bindShell();
  const input = document.getElementById('q');
  input.focus();
  input.setSelectionRange(input.value.length, input.value.length);
  document.querySelectorAll('.file-row').forEach((row) => {
    const item = data.items.find((i) => i.path === row.dataset.path);
    row.onclick = () => {
      if (item.isFolder) { state.query = ''; location.hash = browseHash(item.path); return; }
      document.querySelectorAll('.file-row').forEach((r) => r.setAttribute('aria-selected', String(r === row)));
      renderPreview(item, true);
    };
  });
  renderPreview(null);
}

// ---------- เรียกดูโฟลเดอร์ ----------
async function renderBrowse(path, file) {
  state.query = '';
  if (state.listPath !== path) {
    try {
      state.list = await api(`/api/list?path=${encodeURIComponent(path)}`);
      state.listPath = path;
      state.filter = '';
    } catch (err) {
      if (err.status === 401) { state.session = null; return render(); }
      state.list = null;
      state.listPath = null;
      app.innerHTML = shell(`<a class="small" href="${browseHash(parentOf(path))}">← กลับ</a><p class="error-text">${esc(err.message)}</p>`);
      bindShell();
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
        ${list.crumbs.map((c, i) => (i === list.crumbs.length - 1
          ? `<span class="current">${esc(c.name)}</span>`
          : `<a href="${browseHash(c.path)}">${esc(c.name)}</a><span aria-hidden="true">›</span>`)).join('')}
      </nav>
    </div>
    <div class="title-row">
      <h1 class="display">${esc(list.name)}</h1>
      <span class="small muted">${folders} โฟลเดอร์ · ${list.items.length - folders} ไฟล์</span>
      <span class="pill">${icon('lock')}อ่านและดาวน์โหลดได้เท่านั้น</span>
      <span class="title-actions">
        <label class="search filter-box"><span class="sr-only">กรองในโฟลเดอร์นี้</span>${icon('search')}
          <input class="input" id="filter" type="search" placeholder="กรองในโฟลเดอร์นี้" value="${esc(state.filter)}"></label>
        <a class="btn btn-secondary btn-sm" href="${zipUrl(list.path)}" download>${icon('download')}ดาวน์โหลดทั้งโฟลเดอร์</a>
      </span>
    </div>
    <div class="split">
      <section class="files" aria-label="รายการไฟล์">
        <div class="files-head" aria-hidden="true"><span></span><span>ชื่อ</span><span class="date">แก้ไขล่าสุด</span><span class="size">ขนาด</span></div>
        <div class="file-list" id="file-list" role="listbox" aria-label="ไฟล์และโฟลเดอร์"></div>
      </section>
      <section class="preview" id="preview" aria-label="ตัวอย่างไฟล์"></section>
    </div>`);
  bindShell();
  document.getElementById('up').onclick = () => { location.hash = browseHash(parentOf(list.path)); };
  const filter = document.getElementById('filter');
  filter.oninput = () => { state.filter = filter.value; renderFileList(); };
  renderFileList();
  renderPreview(list.items.find((i) => i.path === state.selectedPath && !i.isFolder) || null);
}

function renderFileList() {
  const box = document.getElementById('file-list');
  const f = state.filter.trim().toLowerCase();
  const items = state.list.items.filter((i) => !f || i.name.toLowerCase().includes(f));
  if (!items.length) {
    box.innerHTML = `<div class="empty">${state.list.items.length ? 'ไม่พบชื่อที่กรองในโฟลเดอร์นี้' : 'ไม่มีไฟล์ในโฟลเดอร์นี้'}</div>`;
    return;
  }
  box.innerHTML = items.map((i) => `
    <button class="file-row" type="button" role="option" data-path="${esc(i.path)}" aria-selected="${i.path === state.selectedPath}" title="${esc(i.name)}">
      ${kindBadge(i)}
      <span class="name">${esc(i.name)}</span>
      <span class="date">${esc(fmtDate(i.modified))}</span>
      <span class="size">${esc(i.sizeText)}</span>
    </button>`).join('');
  box.querySelectorAll('.file-row').forEach((row) => {
    const item = state.list.items.find((i) => i.path === row.dataset.path);
    row.onclick = () => {
      if (item.isFolder) { location.hash = browseHash(item.path); return; }
      state.selectedPath = item.path;
      history.replaceState(null, '', browseHash(state.list.path, item.path));
      box.querySelectorAll('.file-row').forEach((r) => r.setAttribute('aria-selected', String(r === row)));
      renderPreview(item);
    };
    row.ondblclick = () => { if (!item.isFolder) window.open(fileUrl(item.path, !item.canPreview), '_blank', 'noopener'); };
    row.onkeydown = (e) => {
      if (e.key === 'Backspace' && state.list.path) { e.preventDefault(); location.hash = browseHash(parentOf(state.list.path)); }
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault();
        (e.key === 'ArrowDown' ? row.nextElementSibling : row.previousElementSibling)?.focus();
      }
    };
  });
}

function renderPreview(item, showLocation) {
  const pane = document.getElementById('preview');
  if (!item) {
    pane.innerHTML = `
      <div class="preview-bar"><div class="info"><div class="pname">เลือกไฟล์เพื่อดูตัวอย่าง</div></div></div>
      <div class="preview-body"><p class="preview-msg">คลิกไฟล์เพื่อดูตัวอย่าง PDF หรือดาวน์โหลด<br>ดับเบิลคลิกเพื่อเปิดในแท็บใหม่</p></div>`;
    return;
  }
  pane.innerHTML = `
    <div class="preview-bar">
      <div class="info">
        <div class="pname">${esc(item.name)}</div>
        <div class="pmeta">${esc(item.extension)} · ${esc(item.sizeText)} · ${esc(fmtDate(item.modified))}</div>
      </div>
      ${showLocation ? `<a class="btn btn-dark" href="${browseHash(parentOf(item.path), item.path)}">${icon('folder')}ไปที่โฟลเดอร์</a>` : ''}
      ${item.canPreview ? `<a class="btn btn-dark" href="${fileUrl(item.path)}" target="_blank" rel="noopener">${icon('open')}เปิดในแท็บใหม่</a>` : ''}
      <a class="btn btn-primary btn-sm" href="${fileUrl(item.path, true)}" download>${icon('download')}ดาวน์โหลด</a>
    </div>
    <div class="preview-body">
      ${item.canPreview
        ? `<iframe src="${fileUrl(item.path)}" title="ตัวอย่าง ${esc(item.name)}"></iframe>`
        : `<p class="preview-msg">ไฟล์ ${esc(item.extension)} ดูตัวอย่างในเบราว์เซอร์ไม่ได้ — กด “ดาวน์โหลด” แล้วเปิดด้วยโปรแกรมในเครื่อง</p>`}
    </div>
    <div class="preview-note">ไฟล์ที่ดาวน์โหลดเป็นสำเนา แก้ไขในเครื่องตัวเองได้โดยไม่กระทบไฟล์ต้นฉบับ</div>`;
}

// ---------- ตั้งค่า (ผู้เขียนโปรแกรม) ----------
let pickerPath = null;

async function renderAdmin() {
  const s = state.session;
  if (!s.isAdmin) {
    app.innerHTML = page(`
      <span class="badge-admin">ผู้เขียนโปรแกรมเท่านั้น</span>
      <h1 class="display">ตั้งค่า Control Drawings</h1>
      <form id="admin-login" class="login-form">
        <label class="field">รหัสผ่านผู้เขียนโปรแกรม<input class="input" type="password" id="pw" autocomplete="current-password" required></label>
        <p class="error-text small" id="login-error" role="alert"></p>
        <button class="btn btn-primary btn-block" type="submit">เข้าสู่การตั้งค่า</button>
      </form>
      <a class="small" href="#/">← กลับ</a>`);
    const pw = document.getElementById('pw');
    pw.focus();
    document.getElementById('admin-login').onsubmit = async (e) => {
      e.preventDefault();
      try {
        await post('/api/admin/login', { password: pw.value });
        state.session = null;
        render();
      } catch (err) { document.getElementById('login-error').textContent = err.message; }
    };
    return;
  }

  let settings;
  try { settings = await api('/api/admin/settings'); } catch (err) { toast(err.message); return; }
  if (pickerPath === null) pickerPath = parentOf(settings.rootFolder || '');
  let folders = { path: pickerPath, parent: '', folders: [] };
  try { folders = await api('/api/admin/folders?path=' + encodeURIComponent(pickerPath)); } catch (err) { toast(err.message); }
  const crumbs = [{ name: settings.sharePathDisplay, path: '' }];
  folders.path.split('/').filter(Boolean).reduce((acc, part) => {
    const p = acc ? acc + '/' + part : part;
    crumbs.push({ name: part, path: p });
    return p;
  }, '');

  app.innerHTML = page(`
    <div style="display:flex;flex-wrap:wrap;gap:10px;align-items:center">
      <span class="badge-admin">ผู้เขียนโปรแกรมเท่านั้น</span>
      <span style="margin-left:auto;display:flex;gap:8px">
        <a class="btn btn-secondary btn-sm" href="#/">ไปหน้าหลัก</a>
        <button class="btn btn-secondary btn-sm" type="button" id="admin-logout">ออกจากการตั้งค่า</button>
      </span>
    </div>
    <h1 class="display">ตั้งค่า</h1>

    <section class="settings-block" aria-labelledby="f-h">
      <h2 id="f-h" class="section">1. โฟลเดอร์กลางที่จะอ่าน</h2>
      <div class="box cream">ปัจจุบัน: <strong style="overflow-wrap:anywhere">${esc(settings.folderPath || 'ยังไม่ได้เลือก')}</strong><br>
        <span class="small">${esc(scanText(settings.scan))}</span></div>
      <div class="picker">
        <div class="crumbs">${crumbs.map((c, i) => (i === crumbs.length - 1
          ? `<span class="current">${esc(c.name)}</span>`
          : `<button class="link-btn" type="button" data-nav="${esc(c.path)}">${esc(c.name)}</button><span aria-hidden="true">›</span>`)).join('')}</div>
        <div class="picker-list">
          ${folders.folders.map((f) => `
            <div class="picker-row">
              <button class="link-btn picker-open" type="button" data-nav="${esc(f.path)}">${icon('folder')}${esc(f.name)}</button>
              <button class="btn btn-secondary btn-sm" type="button" data-choose="${esc(f.path)}">เลือกโฟลเดอร์นี้</button>
            </div>`).join('') || '<div class="empty">ไม่มีโฟลเดอร์ย่อย</div>'}
        </div>
      </div>
    </section>

    <section class="settings-block" aria-labelledby="v-h">
      <h2 id="v-h" class="section">2. User / Password สำหรับเชื่อมต่อ</h2>
      <p class="small muted" style="margin:0">เครื่องที่ยังไม่ได้เชื่อมต่อจะถูกถาม User/Password นี้ครั้งแรก · ${settings.viewerUser ? `ปัจจุบัน: <strong>${esc(settings.viewerUser)}</strong> — เปลี่ยนแล้วทุกเครื่องต้องใส่ใหม่` : '<strong>ยังไม่ได้ตั้ง</strong>'}</p>
      <form id="viewer" class="viewer-form">
        <label class="field">User<input class="input" id="v-user" value="${esc(settings.viewerUser || '')}" required maxlength="50"></label>
        <label class="field">Password (อย่างน้อย 6 ตัวอักษร)<input class="input" id="v-pass" type="password" required minlength="6" autocomplete="new-password"></label>
        <button class="btn btn-primary" type="submit">บันทึก User/Password</button>
      </form>
      <p class="error-text small" id="viewer-error" role="alert"></p>
    </section>`, true);

  document.getElementById('admin-logout').onclick = async () => {
    await post('/api/admin/logout').catch(() => {});
    state.session = null;
    location.hash = '#/';
  };
  app.querySelectorAll('[data-nav]').forEach((b) => { b.onclick = () => { pickerPath = b.dataset.nav; renderAdmin(); }; });
  app.querySelectorAll('[data-choose]').forEach((b) => {
    b.onclick = async () => {
      b.disabled = true;
      b.textContent = 'กำลังสแกน…';
      try {
        const r = await post('/api/admin/folder', { path: b.dataset.choose });
        state.session = null;
        state.listPath = null;
        toast(`เลือก ${r.folderPath} แล้ว — ${scanText(r.scan)}`);
        render();
      } catch (err) { toast(err.message); b.disabled = false; }
    };
  });
  document.getElementById('viewer').onsubmit = async (e) => {
    e.preventDefault();
    try {
      await post('/api/admin/viewer', { user: document.getElementById('v-user').value, password: document.getElementById('v-pass').value });
      state.session = null;
      toast('บันทึก User/Password แล้ว');
      render();
    } catch (err) { document.getElementById('viewer-error').textContent = err.message; }
  };
}

render();
