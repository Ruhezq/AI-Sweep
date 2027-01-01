'use strict';

/* ============================================================
   Sweep hyper —— 界面逻辑
   与 C# 宿主通过 window.chrome.webview 通信
   ============================================================ */

const $ = (id) => document.getElementById(id);
const els = {};
[
  'titlebar','tlMin','tlMax','tlClose','maxIcon','vaultDot','main',
  'view-clean','view-vault','view-settings','dialNum','dialUnit','headSub',
  'diskInfo','btnScan','btnScanText','btnCancel','progTrack','progFill','progText',
  'filters','resultScroll','welcome','groups','actionbar','selCount','selSize',
  'btnSelectSafe','btnDeleteDirect','btnClean',
  'vaultSum','btnOpenVault','btnPurgeAll','batches',
  'qdirBox','btnQDir','btnQDirDefault',
  'dirList','btnAddDir','excludeList','btnAddExclude','ruleList','about',
  'modalMask','modal','modalTitle','modalText','modalList','modalCancel','modalOk','toast'
].forEach((id) => { els[id] = $(id); });

const S = {
  view: 'clean',
  scanning: false,
  config: null,
  rules: null,
  result: null,
  sel: new Set(),
  filter: 'ai',
  collapsed: new Set(),
  info: null,
  busy: false
};

const ICON = {
  sparkles: '\u2726', doc: '\u25A4', chip: '\u25A3', image: '\u25A8', code: '\u2318',
  search: '\u2315', scan: '\u25CE', box: '\u25A2', clock: '\u25F7', alert: '\u25B3',
  trash: '\u232B', folder: '\u25B1', gear: '\u2699'
};

/* ----------------------------- 桥 ----------------------------- */

let seq = 0;
const pending = new Map();

function bridge() {
  if (window.chrome && window.chrome.webview) return window.chrome.webview;
  return null;
}

function send(type, payload) {
  return new Promise((resolve, reject) => {
    const wv = bridge();
    if (!wv) { reject(new Error('宿主未就绪')); return; }
    const id = 'r' + (++seq);
    pending.set(id, { resolve, reject });
    try {
      wv.postMessage(JSON.stringify({ id, type, payload: payload || {} }));
    } catch (e) {
      pending.delete(id);
      reject(e);
    }
  });
}

function bindBridge() {
  const wv = bridge();
  if (!wv) { setTimeout(bindBridge, 40); return; }
  wv.addEventListener('message', (ev) => {
    let msg;
    try { msg = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data; }
    catch (e) { return; }
    if (!msg) return;

    if (msg.event) { onEvent(msg.event, msg.data); return; }
    const p = pending.get(msg.id);
    if (!p) return;
    pending.delete(msg.id);
    if (msg.ok) p.resolve(msg.data);
    else p.reject(new Error(msg.error || '操作失败'));
  });
}

function onEvent(name, data) {
  if (name === 'scan:progress') {
    const pct = Math.max(0, Math.min(100, data.percent || 0));
    els.progFill.style.width = pct + '%';
    els.progText.hidden = false;
    els.progText.textContent = (data.currentRule ? data.currentRule + ' · ' : '')
      + '已找到 ' + (data.foundCount || 0) + ' 项 / ' + (data.foundSizeText || '0 B');
    if (data.foundSizeText) setDial(data.foundSizeText);
    return;
  }
  if (name === 'clean:progress') {
    const total = data.total || 1;
    const pct = Math.round((data.done || 0) * 100 / total);
    els.progFill.style.width = pct + '%';
    els.progText.hidden = false;
    els.progText.textContent = '正在处理 ' + (data.done || 0) + ' / ' + total
      + (data.freedText ? ' · 已清出 ' + data.freedText : '');
  }
}

/* ----------------------------- 工具 ----------------------------- */

function h(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text != null) e.textContent = text;
  return e;
}

function bytesText(n) {
  if (!n || n <= 0) return '0 B';
  const u = ['B', 'KB', 'MB', 'GB', 'TB'];
  const i = Math.min(Math.floor(Math.log(n) / Math.log(1024)), u.length - 1);
  const v = n / Math.pow(1024, i);
  return (v >= 100 ? v.toFixed(0) : v.toFixed(1)) + ' ' + u[i];
}

function setDial(text) {
  const m = String(text).match(/^([\d.]+)\s*([A-Za-z]+)$/);
  if (!m) { els.dialNum.textContent = text; els.dialUnit.textContent = ''; return; }
  els.dialNum.textContent = m[1];
  els.dialUnit.textContent = m[2];
}

let toastTimer = null;
function toast(msg) {
  els.toast.textContent = msg;
  els.toast.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => els.toast.classList.remove('show'), 2400);
}

function fmtTime(ms) {
  if (!ms) return '';
  const d = new Date(ms);
  const pad = (n) => String(n).padStart(2, '0');
  return d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate())
    + ' ' + pad(d.getHours()) + ':' + pad(d.getMinutes());
}

/* ----------------------------- 弹窗 ----------------------------- */

let modalOkFn = null;

function confirmBox(opts) {
  return new Promise((resolve) => {
    els.modalTitle.textContent = opts.title || '';
    els.modalTitle.className = 'modal-title' + (opts.danger ? ' danger' : '');
    els.modalText.textContent = opts.text || '';
    els.modalList.innerHTML = '';
    (opts.items || []).forEach((it) => {
      const row = h('div', 'mli');
      row.appendChild(h('span', 'mn', it.name));
      row.appendChild(h('span', 'ms', it.size || ''));
      els.modalList.appendChild(row);
    });
    els.modalOk.textContent = opts.okText || '确定';
    els.modalOk.className = 'btn ' + (opts.danger ? 'danger-solid' : 'primary');
    els.modalCancel.hidden = !!opts.noCancel;
    els.modalMask.hidden = false;
    modalOkFn = () => { closeModal(); resolve(true); };
  });
}

function closeModal() {
  els.modalMask.hidden = true;
  modalOkFn = null;
  if (modalResolve) { const r = modalResolve; modalResolve = null; r(false); }
}
let modalResolve = null;

els.modalOk.addEventListener('click', () => { if (modalOkFn) modalOkFn(); });
els.modalCancel.addEventListener('click', () => closeModal());
els.modalMask.addEventListener('click', (e) => { if (e.target === els.modalMask) closeModal(); });

/* ----------------------------- 窗口 ----------------------------- */

els.tlMin.addEventListener('click', () => send('win:minimize').catch(() => {}));
els.tlClose.addEventListener('click', () => send('win:close').catch(() => {}));
els.tlMax.addEventListener('click', async () => {
  try {
    const r = await send('win:maximize');
    setMaxIcon(r && r.maximized);
  } catch (e) { /* ignore */ }
});

function setMaxIcon(maxed) {
  els.maxIcon.innerHTML = maxed
    ? '<rect x="2.2" y="4.2" width="5.6" height="5.6" rx="1.3" fill="none" stroke="currentColor" stroke-width="1.25"/><path d="M4.6 4.2V2.9c0-.4.3-.7.7-.7h4.4c.4 0 .7.3.7.7v4.4c0 .4-.3.7-.7.7h-1.3" fill="none" stroke="currentColor" stroke-width="1.25"/>'
    : '<rect x="2.4" y="2.4" width="7.2" height="7.2" rx="1.6" fill="none" stroke="currentColor" stroke-width="1.3"/>';
}

els.titlebar.addEventListener('mousedown', (e) => {
  if (e.button !== 0) return;
  if (e.target.closest('.wb') || e.target.closest('.tab')) return;
  send('win:dragStart').catch(() => {});
});

els.titlebar.addEventListener('dblclick', (e) => {
  if (e.target.closest('.wb') || e.target.closest('.tab')) return;
  send('win:maximize').then((r) => setMaxIcon(r && r.maximized)).catch(() => {});
});

document.querySelectorAll('.rz').forEach((el) => {
  el.addEventListener('mousedown', (e) => {
    if (e.button !== 0) return;
    send('win:resizeStart', { dir: el.dataset.dir }).catch(() => {});
  });
});

/* ----------------------------- 视图切换 ----------------------------- */

document.querySelectorAll('.tab').forEach((tab) => {
  tab.addEventListener('click', () => switchView(tab.dataset.view));
});

function switchView(view) {
  S.view = view;
  document.querySelectorAll('.tab').forEach((t) => t.classList.toggle('active', t.dataset.view === view));
  document.querySelectorAll('.view').forEach((v) => v.classList.toggle('active', v.id === 'view-' + view));
  if (view === 'vault') loadVault();
  if (view === 'settings') loadSettings();
  if (view === 'clean') refreshDisk();
}

/* ----------------------------- 磁盘信息 ----------------------------- */

async function refreshDisk() {
  try {
    const r = await send('disk:usage');
    els.diskInfo.innerHTML = '';
    (r.drives || []).forEach((d) => {
      const box = h('div', 'disk' + (d.usedPercent >= 88 ? ' full' : ''));
      box.appendChild(h('b', null, d.name));
      const bar = h('div', 'bar');
      const fill = h('i');
      fill.style.width = Math.min(100, d.usedPercent) + '%';
      bar.appendChild(fill);
      box.appendChild(bar);
      box.appendChild(h('span', null, '剩 ' + d.freeText));
      els.diskInfo.appendChild(box);
    });
  } catch (e) { /* ignore */ }
}

/* ----------------------------- 扫描 ----------------------------- */

els.btnScan.addEventListener('click', startScan);
els.btnCancel.addEventListener('click', cancelScan);

async function startScan() {
  if (S.scanning) return;
  S.scanning = true;
  S.sel.clear();
  els.btnScan.disabled = true;
  els.btnScanText.textContent = '扫描中';
  els.btnCancel.hidden = false;
  els.progTrack.hidden = false;
  els.progFill.style.width = '0%';
  els.progText.hidden = false;
  els.progText.textContent = '正在准备…';
  els.headSub.textContent = '正在扫描，稍等片刻…';
  els.welcome.hidden = true;

  try {
    // 一次扫全部规则：AI 垃圾是主角，系统垃圾是顺手带走的
    const result = await send('scan:start', {});
    S.result = result;

    const cats = result.categories || [];
    let aiCat = { count: 0, size: 0 };
    cats.forEach((c) => { if (c.key === 'ai') aiCat = c; });

    // 非 AI 的分组默认收起来，第一眼只看 AI 这一块
    S.collapsed = new Set();
    (result.groups || []).forEach((g) => { if (g.category !== 'ai') S.collapsed.add(g.ruleId); });
    if ((aiCat.count || 0) === 0) S.filter = 'all';

    const otherCount = Math.max(0, (result.totalCount || 0) - (aiCat.count || 0));
    const otherSize = Math.max(0, (result.totalSize || 0) - (aiCat.size || 0));
    const secs = (result.durationMs / 1000).toFixed(1);

    setDial(bytesText(aiCat.size || 0));
    if ((result.totalCount || 0) === 0) {
      els.headSub.textContent = '很干净，没扫出需要清理的东西';
    } else if ((aiCat.count || 0) === 0) {
      els.headSub.textContent = '这次没扫出 AI 垃圾 · 另有 ' + otherCount + ' 项（'
        + bytesText(otherSize) + '）系统垃圾可顺手带走 · 用时 ' + secs + ' 秒';
    } else {
      els.headSub.textContent = 'AI 垃圾 ' + aiCat.count + ' 项 · 另有 ' + otherCount + ' 项（'
        + bytesText(otherSize) + '）系统垃圾和别的大件可顺手带走 · 用时 ' + secs + ' 秒';
    }
    renderFilters(result);
    renderResult();
    autoSelectSafe();
    els.actionbar.hidden = result.totalCount === 0;
  } catch (e) {
    toast('扫描失败：' + e.message);
    els.headSub.textContent = '扫描失败';
  } finally {
    S.scanning = false;
    els.btnScan.disabled = false;
    els.btnScanText.textContent = '重新扫描';
    els.btnCancel.hidden = true;
    els.progTrack.hidden = true;
    els.progText.hidden = true;
  }
}

async function cancelScan() {
  try { await send('scan:cancel'); } catch (e) { /* ignore */ }
  els.progText.textContent = '正在停止…';
}

function renderFilters(result) {
  els.filters.innerHTML = '';
  const mk = (key, name, count, sizeText, color) => {
    const chip = h('button', 'chip' + (S.filter === key ? ' active' : ''));
    if (color) {
      const sw = h('span', 'swatch');
      sw.style.background = color;
      chip.appendChild(sw);
    }
    chip.appendChild(document.createTextNode(name));
    chip.appendChild(h('span', 'n', count + ' 项 · ' + sizeText));
    chip.addEventListener('click', () => {
      S.filter = key;
      renderFilters(S.result);
      renderResult();
    });
    els.filters.appendChild(chip);
  };
  mk('all', '全部', result.totalCount, result.totalSizeText, '');
  (result.categories || []).forEach((c) => {
    if (c.count === 0) return;
    mk(c.key, c.name, c.count, c.sizeText, c.color);
  });
}

/* ----------------------------- 结果渲染 ----------------------------- */

function visibleGroups() {
  if (!S.result) return [];
  return (S.result.groups || []).filter((g) => S.filter === 'all' || g.category === S.filter);
}

function renderResult() {
  els.groups.innerHTML = '';
  const groups = visibleGroups();
  if (groups.length === 0) {
    els.welcome.hidden = false;
    els.welcome.querySelector('.wc-title').textContent = S.result ? '这个分类里没有东西' : '还没开始扫描';
    return;
  }
  els.welcome.hidden = true;

  groups.forEach((g) => {
    const box = h('div', 'group');

    const head = h('div', 'ghead');
    const ico = h('div', 'g-ico', ICON[g.icon] || ICON.box);
    head.appendChild(ico);
    const titleWrap = h('div');
    titleWrap.style.minWidth = '0';
    const nameLine = h('div');
    nameLine.style.display = 'flex';
    nameLine.style.alignItems = 'center';
    nameLine.style.gap = '8px';
    nameLine.appendChild(h('span', 'g-name', g.ruleName));
    nameLine.appendChild(h('span', 'g-risk r-' + g.risk, g.riskLabel));
    if (g.category === 'ai') nameLine.appendChild(h('span', 'g-ai', 'AI 专项'));
    titleWrap.appendChild(nameLine);
    head.appendChild(titleWrap);

    const right = h('div', 'g-right');
    right.appendChild(h('span', 'g-size', g.sizeText));
    right.appendChild(h('span', 'g-count', g.count + ' 项'));
    const collapsed = S.collapsed.has(g.ruleId);
    const toggle = h('button', 'g-toggle', collapsed ? '展开' : '收起');
    right.appendChild(toggle);
    head.appendChild(right);

    head.addEventListener('click', (e) => {
      if (e.target.closest('.g-toggle')) return;
      toggleGroup(g.ruleId);
    });
    toggle.addEventListener('click', () => toggleGroup(g.ruleId));

    box.appendChild(head);

    const ex = h('div', 'gexplain');
    if (g.explain) {
      if (g.explain.what) ex.appendChild(exLine('这是什么', g.explain.what, false));
      if (g.explain.effect) ex.appendChild(exLine('删了会怎样', g.explain.effect, false));
      if (g.explain.keep) ex.appendChild(exLine('要注意', g.explain.keep, true));
    }
    box.appendChild(ex);

    const rows = h('div', 'rows');
    if (!collapsed) {
      (g.items || []).forEach((it) => rows.appendChild(renderRow(it)));
    } else {
      ex.style.display = 'none';
    }
    if (collapsed) ex.style.display = 'none';
    box.appendChild(rows);
    els.groups.appendChild(box);
  });
  updateSel();
}

function exLine(label, text, keep) {
  const line = h('div', 'ex-line' + (keep ? ' keep' : ''));
  line.appendChild(h('i', null, label));
  line.appendChild(h('span', null, text));
  return line;
}

function toggleGroup(ruleId) {
  if (S.collapsed.has(ruleId)) S.collapsed.delete(ruleId);
  else S.collapsed.add(ruleId);
  renderResult();
}

function renderRow(it) {
  const row = h('div', 'row' + (S.sel.has(it.id) ? ' sel' : ''));
  row.dataset.id = it.id;

  const cb = h('label', 'cb');
  const input = document.createElement('input');
  input.type = 'checkbox';
  input.checked = S.sel.has(it.id);
  cb.appendChild(input);
  cb.appendChild(document.createElement('span'));
  input.addEventListener('change', () => {
    if (input.checked) S.sel.add(it.id);
    else S.sel.delete(it.id);
    row.classList.toggle('sel', input.checked);
    updateSel();
  });
  row.appendChild(cb);

  row.appendChild(h('div', 'row-ico', ICON[it.icon] || ICON.box));

  const meta = h('div', 'row-meta');
  const top = h('div', 'row-top');
  top.appendChild(h('span', 'row-name', it.name));
  top.appendChild(h('span', 'row-size', it.sizeText));
  top.appendChild(h('span', 'row-risk r-' + it.risk, it.riskLabel));
  meta.appendChild(top);

  if (it.hint) meta.appendChild(h('div', 'row-hint', it.hint));
  if (it.special === 'recycle-bin') {
    meta.appendChild(h('div', 'row-hint', '清空后无法恢复，需要用「清空回收站」处理'));
  } else {
    meta.appendChild(h('div', 'row-path', it.sub || ''));
  }
  row.appendChild(meta);

  const act = h('button', 'row-act', '\u2197');
  act.title = '在资源管理器中打开';
  act.addEventListener('click', (e) => {
    e.stopPropagation();
    send('shell:open', { path: it.path }).catch(() => toast('打不开这个位置'));
  });
  row.appendChild(act);

  return row;
}

function selectedItems() {
  if (!S.result) return [];
  const map = new Map();
  (S.result.items || []).forEach((it) => map.set(it.id, it));
  const out = [];
  S.sel.forEach((id) => { const it = map.get(id); if (it) out.push(it); });
  return out;
}

function updateSel() {
  const items = selectedItems();
  let size = 0;
  items.forEach((it) => { size += it.size || 0; });
  els.selCount.textContent = items.length;
  els.selSize.textContent = bytesText(size);
  const has = items.length > 0;
  els.btnClean.disabled = !has;
  els.btnDeleteDirect.disabled = !has;
}

function autoSelectSafe() {
  S.sel.clear();
  (S.result.items || []).forEach((it) => {
    if (it.risk === 'safe' && it.special !== 'recycle-bin') S.sel.add(it.id);
  });
  renderResult();
}

els.btnSelectSafe.addEventListener('click', () => {
  if (!S.result) return;
  S.sel.clear();
  (S.result.items || []).forEach((it) => {
    if (S.filter !== 'all' && it.category !== S.filter) return;
    if (it.risk === 'safe' && it.special !== 'recycle-bin') S.sel.add(it.id);
  });
  renderResult();
  toast('已勾选全部「放心删」的项目');
});

/* ----------------------------- 清理 ----------------------------- */

els.btnClean.addEventListener('click', async () => {
  const items = selectedItems();
  if (items.length === 0) return;
  const recycle = items.filter((i) => i.special === 'recycle-bin');
  const normal = items.filter((i) => i.special !== 'recycle-bin');
  if (normal.length === 0 && recycle.length > 0) {
    emptyRecycleFlow(recycle);
    return;
  }

  let size = 0;
  normal.forEach((i) => { size += i.size; });
  const ok = await confirmBox({
    title: '把这 ' + normal.length + ' 项搬进隔离区？',
    text: '共 ' + bytesText(size) + '。搬进去随时可以在「隔离区」里还原，确认不要了再彻底删。'
      + (recycle.length ? '\n回收站不走隔离区，需要单独清空。' : ''),
    items: normal.slice(0, 40).map((i) => ({ name: i.name, size: i.sizeText })),
    okText: '搬进隔离区'
  });
  if (!ok) return;

  S.busy = true;
  els.progTrack.hidden = false;
  els.progFill.style.width = '0%';
  try {
    const r = await send('clean:run', { items: normal });
    showResultToast(r, '隔离');
    applyCleanResult(r);
    if (recycle.length) emptyRecycleFlow(recycle);
  } catch (e) {
    toast('清理失败：' + e.message);
  } finally {
    S.busy = false;
    els.progTrack.hidden = true;
    els.progText.hidden = true;
  }
});

els.btnDeleteDirect.addEventListener('click', async () => {
  const items = selectedItems().filter((i) => i.special !== 'recycle-bin');
  if (items.length === 0) return;
  let size = 0;
  items.forEach((i) => { size += i.size; });

  const ok = await confirmBox({
    title: '彻底删除，删完没法还原',
    text: '下面这 ' + items.length + ' 项（共 ' + bytesText(size) + '）会被直接删掉，不进隔离区，删错了找不回来。',
    items: items.slice(0, 40).map((i) => ({ name: i.name, size: i.sizeText })),
    okText: '彻底删除',
    danger: true
  });
  if (!ok) return;

  S.busy = true;
  els.progTrack.hidden = false;
  try {
    const r = await send('clean:deleteDirect', { items: items });
    showResultToast(r, '删除');
    applyCleanResult(r);
  } catch (e) {
    toast('删除失败：' + e.message);
  } finally {
    S.busy = false;
    els.progTrack.hidden = true;
    els.progText.hidden = true;
  }
});

function applyCleanResult(r) {
  // 只把真正处理掉的条目从结果里剔除，没搬走的原样留着
  const gone = new Set();
  (r.movedPaths || []).forEach((p) => gone.add(p));
  (r.deletedPaths || []).forEach((p) => gone.add(p));
  if (gone.size === 0) { updateSel(); return; }

  S.result.items = (S.result.items || []).filter((it) => !gone.has(it.path));
  S.result.groups = (S.result.groups || []).map((g) => {
    const items = (g.items || []).filter((it) => !gone.has(it.path));
    let size = 0;
    items.forEach((it) => { size += it.size || 0; });
    return Object.assign({}, g, { items: items, count: items.length, size: size, sizeText: bytesText(size) });
  }).filter((g) => g.count > 0);

  S.result.totalCount = S.result.items.length;
  let total = 0;
  S.result.items.forEach((it) => { total += it.size || 0; });
  S.result.totalSize = total;
  S.result.totalSizeText = bytesText(total);
  setDial(S.result.totalSizeText || '0 B');
  els.headSub.textContent = S.result.totalCount > 0
    ? '还剩 ' + S.result.totalCount + ' 项 · ' + S.result.totalSizeText
    : '清干净了';

  selectedItems().forEach((it) => S.sel.delete(it.id));
  renderFilters(S.result);
  renderResult();
  updateSel();
  if (S.result.totalCount === 0) {
    els.actionbar.hidden = true;
    els.welcome.hidden = false;
    els.welcome.querySelector('.wc-title').textContent = '清干净了';
  }
}

function showResultToast(r, verb) {
  if (!r) return;
  const freed = r.freedText || '0 B';
  if (r.ok && (!r.failed || r.failed === 0)) {
    toast(verb + '完成：' + (verb === '隔离' ? '搬走 ' : '删掉 ')
      + (r.moved != null ? r.moved : r.deleted) + ' 项 · 清出 ' + freed);
    return;
  }
  const fails = r.failures || [];
  if (fails.length > 0) {
    const first = fails[0];
    const msg = verb + '完成一部分 · 清出 ' + freed
      + ' · ' + fails.length + ' 项没成功：' + first.name + '（' + first.reason + '）';
    toast(msg);
    showFailures(fails);
  } else {
    toast(verb + '完成 · 清出 ' + freed);
  }
}

async function showFailures(fails) {
  const lines = fails.slice(0, 12).map((f) => '· ' + f.name + '：' + f.reason).join('\n');
  await confirmBox({
    title: '有几项没处理成功',
    text: (fails.length > 12 ? '共 ' + fails.length + ' 项，这里列出前 12 项：\n' : '') + lines
      + '\n\n常见原因是被别的程序占用，关掉相关程序后再试一次就行。',
    okText: '知道了',
    noCancel: true
  });
}

async function emptyRecycleFlow(recycle) {
  const total = recycle.reduce((a, b) => a + (b.size || 0), 0);
  const ok = await confirmBox({
    title: '清空回收站？',
    text: '回收站里的东西（' + bytesText(total) + '）会被系统直接清空，这个动作不能还原。',
    okText: '清空回收站',
    danger: true
  });
  if (!ok) return;
  try {
    await send('recycle:empty');
    toast('回收站已清空');
    S.result.items = (S.result.items || []).filter((it) => it.special !== 'recycle-bin');
    S.result.groups = (S.result.groups || []).map((g) => {
      const items = (g.items || []).filter((it) => it.special !== 'recycle-bin');
      let size = 0;
      items.forEach((it) => { size += it.size || 0; });
      return Object.assign({}, g, { items: items, count: items.length, size: size, sizeText: bytesText(size) });
    }).filter((g) => g.count > 0);
    S.result.totalCount = S.result.items.length;
    renderFilters(S.result);
    renderResult();
  } catch (e) {
    toast('清空回收站失败：' + e.message);
  }
}

/* ----------------------------- 隔离区 ----------------------------- */

async function loadVault() {
  try {
    const sum = await send('quarantine:list');
    els.vaultSum.textContent = sum.count + ' 项 · ' + sum.sizeText;
    els.vaultDot.hidden = sum.batchCount === 0;
    els.batches.innerHTML = '';
    if (!sum.batches || sum.batches.length === 0) {
      const empty = h('div', 'welcome');
      empty.appendChild(h('div', 'wc-title', '隔离区是空的'));
      empty.appendChild(h('div', 'wc-desc', '清理到隔离区的东西会出现在这里，随时能还原'));
      els.batches.appendChild(empty);
      return;
    }
    sum.batches.forEach((b) => els.batches.appendChild(renderBatch(b)));
  } catch (e) {
    toast('读隔离区失败：' + e.message);
  }
}

function renderBatch(b) {
  const box = h('div', 'batch');
  const head = h('div', 'bhead');
  const left = h('div');
  left.appendChild(h('div', 'b-when', fmtTime(b.createdAt) + ' 的那一批'));
  left.appendChild(h('div', 'b-meta', b.count + ' 项 · ' + b.sizeText));
  head.appendChild(left);

  const acts = h('div', 'b-acts');
  const btnR = h('button', 'btn ghost small', '还原这一批');
  btnR.addEventListener('click', async () => {
    const ok = await confirmBox({
      title: '还原这一批？',
      text: '会把这 ' + b.count + ' 项搬回原来的位置。原来位置要是已经被别的文件占了，会加个后缀放回去。',
      okText: '还原'
    });
    if (!ok) return;
    try {
      const r = await send('quarantine:restore', { batchId: b.batchId });
      toast('还原 ' + r.restored + ' 项' + (r.failed ? ' · ' + r.failed + ' 项失败' : ''));
      loadVault();
    } catch (e) { toast('还原失败：' + e.message); }
  });
  acts.appendChild(btnR);

  const btnP = h('button', 'btn danger-outline small', '彻底删除');
  btnP.addEventListener('click', async () => {
    const ok = await confirmBox({
      title: '彻底删除这一批？',
      text: '这一批（' + b.count + ' 项 · ' + b.sizeText + '）会被永久删除，还原不了。',
      items: (b.entries || []).slice(0, 40).map((e) => ({ name: e.name, size: bytesText(e.size) })),
      okText: '永久删除',
      danger: true
    });
    if (!ok) return;
    try {
      const r = await send('quarantine:purge', { batchId: b.batchId });
      toast('已永久删除 · 清出 ' + r.freedText);
      loadVault();
    } catch (e) { toast('删除失败：' + e.message); }
  });
  acts.appendChild(btnP);
  head.appendChild(acts);
  box.appendChild(head);

  if (b.entries && b.entries.length) {
    const list = h('div', 'bitems');
    b.entries.slice(0, 60).forEach((e) => {
      const row = h('div', 'bitem');
      row.appendChild(h('span', 'bn', e.name));
      row.appendChild(h('span', 'bp', e.originalPath));
      row.appendChild(h('span', 'bs', bytesText(e.size)));
      list.appendChild(row);
    });
    if (b.entries.length > 60) {
      list.appendChild(h('div', 'empty-li', '…还有 ' + (b.entries.length - 60) + ' 项'));
    }
    box.appendChild(list);
  }
  return box;
}

els.btnOpenVault.addEventListener('click', () => send('quarantine:openFolder').catch(() => {}));

els.btnPurgeAll.addEventListener('click', async () => {
  const ok = await confirmBox({
    title: '清空整个隔离区？',
    text: '隔离区里的东西会全部永久删除，还原不了。确定里面没有还想留的？',
    okText: '全部清空',
    danger: true
  });
  if (!ok) return;
  try {
    const r = await send('quarantine:purgeAll');
    toast('隔离区已清空 · 清出 ' + r.freedText);
    loadVault();
  } catch (e) { toast('清空失败：' + e.message); }
});

/* ----------------------------- 设置 ----------------------------- */

async function loadSettings() {
  try {
    if (!S.config) S.config = await send('config:get');
    if (!S.rules) S.rules = await send('rules:list');
    if (!S.info) S.info = await send('app:info');
    renderDirs();
    renderRules();
    renderAbout();
  } catch (e) {
    toast('读设置失败：' + e.message);
  }
}

function renderDirs() {
  const cfg = S.config || {};
  const build = (container, list, onRemove) => {
    container.innerHTML = '';
    if (!list || list.length === 0) {
      container.appendChild(h('div', 'empty-li', '还没有添加'));
      return;
    }
    list.forEach((p) => {
      const li = h('div', 'li');
      li.appendChild(h('span', 'lp', p));
      const x = h('button', 'lx', '\u00d7');
      x.addEventListener('click', () => onRemove(p));
      li.appendChild(x);
      container.appendChild(li);
    });
  };

  build(els.dirList, cfg.customScanDirs, async (p) => {
    const next = (cfg.customScanDirs || []).filter((x) => x !== p);
    S.config = await send('config:save', { customScanDirs: next });
    renderDirs();
  });

  build(els.excludeList, cfg.excludeDirs, async (p) => {
    const next = (cfg.excludeDirs || []).filter((x) => x !== p);
    S.config = await send('config:save', { excludeDirs: next });
    renderDirs();
  });
}

els.btnAddDir.addEventListener('click', async () => {
  const r = await send('dialog:pickFolder');
  if (!r || !r.path) return;
  const list = (S.config.customScanDirs || []).slice();
  if (list.indexOf(r.path) < 0) list.push(r.path);
  S.config = await send('config:save', { customScanDirs: list });
  renderDirs();
  toast('已加入额外扫描目录');
});

els.btnAddExclude.addEventListener('click', async () => {
  const r = await send('dialog:pickFolder');
  if (!r || !r.path) return;
  const list = (S.config.excludeDirs || []).slice();
  if (list.indexOf(r.path) < 0) list.push(r.path);
  S.config = await send('config:save', { excludeDirs: list });
  renderDirs();
  toast('已加入排除目录');
});

function renderRules() {
  const cfg = S.config || {};
  const disabled = new Set(cfg.disabledRules || []);
  const rules = (S.rules && S.rules.rules) || [];
  const cats = (S.rules && S.rules.categories) || [];

  els.ruleList.innerHTML = '';
  cats.forEach((cat) => {
    const inCat = rules.filter((r) => r.category === cat.key);
    if (inCat.length === 0) return;
    els.ruleList.appendChild(h('div', 'rcat', cat.name));
    inCat.forEach((r) => {
      const row = h('div', 'rrow');
      const meta = h('div', 'rmeta');
      meta.appendChild(h('div', 'rn', r.name));
      if (r.explain && r.explain.hint) meta.appendChild(h('div', 'rh', r.explain.hint));
      meta.appendChild(h('div', 'rd', r.desc || ''));
      row.appendChild(meta);

      const sw = h('label', 'switch');
      const input = document.createElement('input');
      input.type = 'checkbox';
      input.checked = !disabled.has(r.id);
      sw.appendChild(input);
      sw.appendChild(document.createElement('span'));
      input.addEventListener('change', async () => {
        const set = new Set((S.config.disabledRules || []));
        if (input.checked) set.delete(r.id);
        else set.add(r.id);
        S.config = await send('config:save', { disabledRules: Array.from(set) });
        toast(input.checked ? '已开启：' + r.name : '已关闭：' + r.name);
      });
      row.appendChild(sw);
      els.ruleList.appendChild(row);
    });
  });
}

function renderAbout() {
  const info = S.info || {};
  els.about.innerHTML = '';
  const add = (k, v) => {
    const line = h('div');
    line.appendChild(h('b', null, k + '：'));
    if (v && String(v).indexOf('\\') >= 0 || v && String(v).indexOf(':') >= 0) {
      const code = h('code', null, String(v));
      line.appendChild(code);
    } else {
      line.appendChild(document.createTextNode(String(v)));
    }
    els.about.appendChild(line);
  };
  add('版本', (info.name || 'AI Sweep') + ' ' + (info.version || ''));
  add('界面引擎', (info.engine || 'WebView2') + '（用系统自带运行时，所以体积小）');
  add('程序大小', info.exeSize || '');
  add('管理员权限', info.elevated ? '是（系统级垃圾也能清）' : '否（用户级清理，够用了）');
  add('隔离区', info.quarantineRoot || '');
  add('配置文件', info.configPath || '');

  const tip = h('div');
  tip.style.marginTop = '10px';
  tip.style.color = '#9ca3af';
  tip.textContent = '所有清理都只在本机进行，不上传任何东西。系统目录、盘符根目录有硬保护，勾了也不会删。';
  els.about.appendChild(tip);
}


/* ----------------------------- 隔离区位置 ----------------------------- */

async function refreshQDir(info) {
  let data = info;
  if (!data) {
    try { data = await send('quarantine:info'); } catch (e) { return; }
  }
  S.qinfo = data;
  if (S.info) S.info.quarantineRoot = data.path || '';
  if (!els.qdirBox) return;

  els.qdirBox.innerHTML = '';
  const row = h('div', 'qdir-path');
  row.appendChild(h('code', null, data.path || ''));
  els.qdirBox.appendChild(row);

  const parts = [];
  parts.push(data.custom ? '你指定的位置' : '自动选的：剩余空间最大的非系统盘');
  if (data.driveFreeText) parts.push('这块盘还剩 ' + data.driveFreeText);
  parts.push('已占用 ' + (data.usedText || '0 B'));
  if (!data.writable) parts.push('这个位置写不进去，换一个吧');
  const meta = h('div', 'qdir-meta');
  meta.textContent = parts.join(' · ');
  els.qdirBox.appendChild(meta);
}

if (els.btnQDir) {
  els.btnQDir.addEventListener('click', async () => {
    const r = await send('dialog:pickFolder').catch(() => null);
    if (!r || !r.path) return;
    try {
      const info = await send('quarantine:setDir', { path: r.path });
      await refreshQDir(info);
      renderAbout();
      toast('隔离区已改到 ' + (info.path || r.path));
    } catch (e) {
      toast('没改成功：' + e.message);
    }
  });
}

if (els.btnQDirDefault) {
  els.btnQDirDefault.addEventListener('click', async () => {
    try {
      const info = await send('quarantine:setDir', { path: '' });
      await refreshQDir(info);
      renderAbout();
      toast('已恢复自动选择：' + (info.path || ''));
    } catch (e) {
      toast('没改成功：' + e.message);
    }
  });
}

/* ----------------------------- 启动 ----------------------------- */

bindBridge();

(async function boot() {
  try {
    setMaxIcon(await send('win:isMaximized').then((r) => r && r.maximized));
  } catch (e) { /* ignore */ }
  await refreshDisk();
  try {
    const sum = await send('quarantine:list');
    els.vaultDot.hidden = sum.batchCount === 0;
  } catch (e) { /* ignore */ }
  await refreshQDir();
  setInterval(refreshDisk, 30000);
})();

/* ----------------------------- 赞赏 ----------------------------- */

const sponsorMask = document.getElementById('sponsorMask');
const btnSponsor = document.getElementById('btnSponsor');
const sponsorClose = document.getElementById('sponsorClose');

function closeSponsor() { if (sponsorMask) sponsorMask.hidden = true; }

if (btnSponsor && sponsorMask) {
  btnSponsor.addEventListener('click', () => { sponsorMask.hidden = false; btnSponsor.blur(); });
}
if (sponsorClose) sponsorClose.addEventListener('click', closeSponsor);
if (sponsorMask) {
  sponsorMask.addEventListener('click', (e) => { if (e.target === sponsorMask) closeSponsor(); });
}

window.addEventListener('keydown', (e) => {
  if (e.key === 'Escape') { closeModal(); closeSponsor(); }
});