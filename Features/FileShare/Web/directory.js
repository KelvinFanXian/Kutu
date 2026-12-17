const entries = document.getElementById('entries');
const rows = Array.from(entries.querySelectorAll('.item'));
const search = document.getElementById('search');
const kind = document.getElementById('kind');
const timeFilter = document.getElementById('timeFilter');
const sort = document.getElementById('sort');
const dateRange = document.getElementById('dateRange');
const dateFrom = document.getElementById('dateFrom');
const dateTo = document.getElementById('dateTo');
const dateError = document.getElementById('dateError');
const resultCount = document.getElementById('resultCount');
const empty = document.getElementById('empty');
const pageSize = document.getElementById('pageSize');
const prevPage = document.getElementById('prevPage');
const nextPage = document.getElementById('nextPage');
const pageInfo = document.getElementById('pageInfo');
const collator = new Intl.Collator('zh-CN', { numeric: true, sensitivity: 'base' });
const preferencesKey = 'kutu.file-list.preferences.v1';
let page = 1;
let filteredRows = rows;

function restorePreferences() {
  try {
    const saved = JSON.parse(localStorage.getItem(preferencesKey));
    if (!saved || typeof saved !== 'object') return;
    const allowed = [
      [kind, ['all', 'folder', 'image', 'document', 'video', 'audio', 'archive', 'other'], saved.kind],
      [timeFilter, ['all', 'today', '7d', '30d', 'custom'], saved.timeFilter],
      [sort, ['recent', 'name', 'oldest', 'largest', 'smallest'], saved.sort],
      [pageSize, ['10', '25', '50', '100'], saved.pageSize]
    ];
    for (const [control, values, value] of allowed) {
      if (values.includes(value)) control.value = value;
    }
    if (/^\d{4}-\d{2}-\d{2}$/.test(saved.dateFrom || '')) dateFrom.value = saved.dateFrom;
    if (/^\d{4}-\d{2}-\d{2}$/.test(saved.dateTo || '')) dateTo.value = saved.dateTo;
  } catch { /* Storage may be unavailable; the page still works with defaults. */ }
}

function savePreferences() {
  try {
    localStorage.setItem(preferencesKey, JSON.stringify({
      kind: kind.value, timeFilter: timeFilter.value, sort: sort.value,
      pageSize: pageSize.value, dateFrom: dateFrom.value, dateTo: dateTo.value
    }));
  } catch { /* Browsing remains usable when storage is blocked. */ }
}

restorePreferences();

for (const row of rows) {
  const time = row.querySelector('time');
  time.textContent = new Date(Number(row.dataset.time)).toLocaleString('zh-CN', {
    year: 'numeric', month: '2-digit', day: '2-digit',
    hour: '2-digit', minute: '2-digit', hour12: false
  });
}

function range() {
  const value = timeFilter.value;
  if (value === 'today') {
    const start = new Date();
    start.setHours(0, 0, 0, 0);
    return [start.getTime(), Infinity];
  }
  if (value === '7d') return [Date.now() - 7 * 86400000, Infinity];
  if (value === '30d') return [Date.now() - 30 * 86400000, Infinity];
  if (value === 'custom') {
    const start = dateFrom.value ? new Date(dateFrom.value + 'T00:00:00').getTime() : -Infinity;
    const end = dateTo.value ? new Date(dateTo.value + 'T00:00:00').getTime() + 86400000 : Infinity;
    return [start, end];
  }
  return [-Infinity, Infinity];
}

function renderPage() {
  const size = Number(pageSize.value);
  const pageCount = Math.max(1, Math.ceil(filteredRows.length / size));
  page = Math.min(page, pageCount);
  const first = (page - 1) * size;
  const shown = new Set(filteredRows.slice(first, first + size));
  for (const row of rows) row.hidden = !shown.has(row);
  resultCount.textContent = filteredRows.length === 0
    ? `显示 0 项 · 共 ${rows.length} 项`
    : `显示 ${first + 1}–${Math.min(first + size, filteredRows.length)} 项 · 匹配 ${filteredRows.length} 项`;
  empty.hidden = filteredRows.length !== 0;
  empty.textContent = rows.length === 0 ? '这个文件夹是空的' : '没有匹配的文件。试试清除筛选。';
  pageInfo.textContent = `第 ${page} / ${pageCount} 页`;
  prevPage.disabled = page <= 1;
  nextPage.disabled = page >= pageCount;
}

function applyFilters() {
  dateRange.hidden = timeFilter.value !== 'custom';
  const [start, end] = range();
  dateError.hidden = start < end;
  if (!dateError.hidden) return;

  const query = search.value.trim().normalize('NFKC').toLocaleLowerCase('zh-CN');
  const selectedKind = kind.value;
  const selectedSort = sort.value;
  rows.sort((a, b) => {
    const aFolder = a.dataset.kind === 'folder';
    const bFolder = b.dataset.kind === 'folder';
    if (aFolder !== bFolder) return aFolder ? -1 : 1;
    const nameOrder = collator.compare(a.dataset.name, b.dataset.name);
    if (selectedSort === 'name') return nameOrder;
    if (selectedSort === 'oldest') return Number(a.dataset.time) - Number(b.dataset.time) || nameOrder;
    if (selectedSort === 'largest') return Number(b.dataset.size) - Number(a.dataset.size) || nameOrder;
    if (selectedSort === 'smallest') return Number(a.dataset.size) - Number(b.dataset.size) || nameOrder;
    return Number(b.dataset.time) - Number(a.dataset.time) || nameOrder;
  });

  filteredRows = rows.filter(row => {
    const isFolder = row.dataset.kind === 'folder';
    const nameMatches = row.dataset.name.normalize('NFKC').toLocaleLowerCase('zh-CN').includes(query);
    const kindMatches = selectedKind === 'all' || row.dataset.kind === selectedKind;
    const modified = Number(row.dataset.time);
    const timeMatches = isFolder || (modified >= start && modified < end);
    return nameMatches && kindMatches && timeMatches;
  });
  for (const row of rows) entries.append(row);
  page = 1;
  renderPage();
}

for (const control of [search, kind, timeFilter, sort, dateFrom, dateTo]) {
  control.addEventListener(control === search ? 'input' : 'change', () => {
    applyFilters();
    if (control !== search) savePreferences();
  });
}
document.getElementById('reset').addEventListener('click', () => {
  search.value = '';
  kind.value = 'all';
  timeFilter.value = 'all';
  sort.value = 'recent';
  dateFrom.value = '';
  dateTo.value = '';
  applyFilters();
  savePreferences();
});
pageSize.addEventListener('change', () => { page = 1; renderPage(); savePreferences(); });
prevPage.addEventListener('click', () => { if (page > 1) { page--; renderPage(); entries.scrollIntoView({ block: 'start' }); } });
nextPage.addEventListener('click', () => {
  if (page * Number(pageSize.value) < filteredRows.length) {
    page++;
    renderPage();
    entries.scrollIntoView({ block: 'start' });
  }
});
applyFilters();

const shareDialog = document.getElementById('shareDialog');
const shareUrl = document.getElementById('shareUrl');
const shareToast = document.getElementById('shareToast');
let shareToastTimer;
function copyWithSelection(text) {
  const field = document.createElement('textarea');
  field.className = 'clipboardField';
  field.value = text;
  field.readOnly = true;
  const previousFocus = document.activeElement;
  document.body.append(field);
  try {
    field.select();
    return document.execCommand('copy');
  } catch {
    return false;
  } finally {
    field.remove();
    previousFocus?.focus({ preventScroll: true });
  }
}
async function copyShareLink(button) {
  const row = button.closest('.item');
  const address = new URL(row.dataset.download, location.origin);
  if (['localhost', '127.0.0.1', '[::1]'].includes(address.hostname)) {
    showShareToast('请用 Kutu 提供的局域网地址打开网页，再复制分享链接。');
    return;
  }
  if (navigator.clipboard?.writeText) {
    try {
      await navigator.clipboard.writeText(address.href);
      showShareToast('已复制下载链接');
      return;
    } catch { }
  }
  if (copyWithSelection(address.href)) {
    showShareToast('已复制下载链接');
    return;
  }
  shareUrl.value = address.href;
  if (!shareDialog.open) shareDialog.showModal();
  shareUrl.focus();
  shareUrl.select();
}
function showShareToast(message) {
  clearTimeout(shareToastTimer);
  shareToast.hidden = false;
  shareToast.textContent = message;
  shareToastTimer = setTimeout(() => { shareToast.hidden = true; }, 3500);
}
for (const button of document.querySelectorAll('.shareAction')) {
  button.addEventListener('click', () => copyShareLink(button));
}
document.getElementById('closeShare').addEventListener('click', () => shareDialog.close());

const previewDialog = document.getElementById('previewDialog');
const previewImage = document.getElementById('previewImage');
const previewFrame = document.getElementById('previewFrame');
const previewText = document.getElementById('previewText');
const previewAudio = document.getElementById('previewAudio');
const previewVideo = document.getElementById('previewVideo');
const previewStatus = document.getElementById('previewStatus');
const previewTitle = document.getElementById('previewTitle');
const downloadPreview = document.getElementById('downloadPreview');
let previewRequest;
let lastPreviewTrigger;
function resetPreview() {
  if (previewRequest) previewRequest.abort();
  previewRequest = undefined;
  for (const element of [previewImage, previewFrame, previewText, previewAudio, previewVideo, previewStatus]) element.hidden = true;
  previewAudio.pause();
  previewVideo.pause();
  for (const element of [previewImage, previewFrame, previewAudio, previewVideo]) element.removeAttribute('src');
  previewText.textContent = '';
  previewStatus.textContent = '';
}
for (const button of document.querySelectorAll('.thumbButton, .previewAction, .previewTrigger')) {
  button.addEventListener('click', () => {
    const row = button.closest('.item');
    resetPreview();
    lastPreviewTrigger = button;
    previewTitle.textContent = row.dataset.name;
    downloadPreview.href = row.dataset.download;
    previewDialog.showModal();
    const url = row.dataset.previewUrl;
    switch (row.dataset.previewKind) {
      case 'image': previewImage.src = url; previewImage.hidden = false; break;
      case 'pdf': previewFrame.src = url; previewFrame.hidden = false; break;
      case 'audio': previewAudio.src = url; previewAudio.hidden = false; break;
      case 'video': previewVideo.src = url; previewVideo.hidden = false; break;
      case 'text':
      case 'office': {
        const office = row.dataset.previewKind === 'office';
        previewStatus.textContent = office ? '仅显示可提取的文字，原文件的排版和图片不会保留。' : '正在读取文件…';
        previewStatus.hidden = false;
        previewRequest = new AbortController();
        const request = previewRequest;
        fetch(url, { signal: request.signal }).then(response => {
          if (!response.ok) throw new Error('无法读取预览内容。');
          return response.text();
        }).then(content => {
          if (!previewDialog.open || previewRequest !== request) return;
          previewText.textContent = content;
          previewText.hidden = false;
          if (!office) previewStatus.hidden = true;
        }).catch(error => {
          if (error.name !== 'AbortError' && previewRequest === request) {
            previewStatus.textContent = '预览失败，可下载原文件后打开。';
            previewStatus.hidden = false;
          }
        });
        break;
      }
      default:
        previewStatus.textContent = '这种文件暂不能在网页中预览，可下载原文件后打开。';
        previewStatus.hidden = false;
    }
  });
}
document.getElementById('closePreview').addEventListener('click', () => previewDialog.close());
previewDialog.addEventListener('click', event => { if (event.target === previewDialog) previewDialog.close(); });
previewDialog.addEventListener('close', () => { resetPreview(); if (lastPreviewTrigger) lastPreviewTrigger.focus(); });

const checksumDialog = document.getElementById('checksumDialog');
const checksumTitle = document.getElementById('checksumTitle');
const checksumMessage = document.getElementById('checksumMessage');
const checksumValue = document.getElementById('checksumValue');
const checksumExpected = document.getElementById('checksumExpected');
let checksumRequest;
function compareChecksum() {
  if (!checksumValue.value) return;
  const expected = checksumExpected.value.trim().toLowerCase();
  checksumMessage.textContent = !expected ? '可粘贴发送端的 SHA-256 进行比对。'
    : !/^[a-f0-9]{64}$/.test(expected) ? '请输入完整的 64 位 SHA-256。'
    : expected === checksumValue.value ? '校验一致，两端文件内容相同。' : '校验不一致，请检查发送端文件。';
}
async function openChecksum(folder, name) {
  if (checksumRequest) checksumRequest.abort();
  const request = new AbortController();
  checksumRequest = request;
  checksumTitle.textContent = '校验 · ' + name;
  checksumValue.value = '';
  checksumExpected.value = '';
  checksumMessage.textContent = '正在计算 SHA-256…';
  if (!checksumDialog.open) checksumDialog.showModal();
  try {
    const query = new URLSearchParams({ path: folder ? folder + '/' + name : name });
    const response = await fetch('/_kutu/checksum?' + query, { signal: request.signal });
    const value = (await response.text()).trim();
    if (!response.ok) throw new Error(value);
    if (!/^[a-f0-9]{64}$/.test(value)) throw new Error('服务器返回了无效的校验值。');
    if (checksumRequest !== request || !checksumDialog.open) return;
    checksumValue.value = value;
    compareChecksum();
  } catch (error) {
    if (checksumRequest === request && checksumDialog.open && !request.signal.aborted)
      checksumMessage.textContent = error.message || '计算失败，请稍后再试。';
  }
}
document.getElementById('previewChecksum').addEventListener('click', () => openChecksum(uploadPath, previewTitle.textContent));
document.getElementById('closeChecksum').addEventListener('click', () => checksumDialog.close());
checksumDialog.addEventListener('close', () => { checksumRequest?.abort(); checksumRequest = undefined; });
checksumExpected.addEventListener('input', compareChecksum);
checksumValue.addEventListener('focus', () => checksumValue.select());

const pick = document.getElementById('pick');
const drop = document.getElementById('drop');
const status = document.getElementById('uploadStatus');
const uploadPanel = document.getElementById('uploadPanel');
const uploadSummary = document.getElementById('uploadSummary');
const uploadStorageKey = 'kutu.upload.tasks.v1';
const currentShare = typeof shareScope === 'string' ? shareScope : '';
const uploadChunkSize = 8 * 1024 * 1024;
const minimumUploadChunkSize = 16 * 1024;
const compatibleChunkSize = 256 * 1024;
const uploadRows = new Map();
const activeUploads = new Map();
const queuedUploads = new Map();
const maxActiveUploads = 2;
let resumeSelection;
let uploadTasks = [];
try {
  const saved = JSON.parse(localStorage.getItem(uploadStorageKey) || '[]');
  if (Array.isArray(saved)) uploadTasks = saved.filter(task =>
    task && typeof task.key === 'string' && typeof task.name === 'string' &&
    typeof task.path === 'string' && Number.isSafeInteger(task.size) &&
    Number.isSafeInteger(task.modified) && Number.isSafeInteger(task.offset)).map(task => ({
      ...task, progress: undefined,
      state: ['queued', 'uploading', 'retry', 'offline'].includes(task.state) ? 'paused' : task.state
    }));
} catch { uploadTasks = []; }
function saveUploads() {
  uploadTasks.sort((a, b) => b.updated - a.updated);
  const completed = uploadTasks.filter(task => task.state === 'done').slice(0, 50);
  uploadTasks = uploadTasks.filter(task => task.state !== 'done' || completed.includes(task));
  try { localStorage.setItem(uploadStorageKey, JSON.stringify(uploadTasks, (key, value) =>
    key === 'progress' ? undefined : value)); } catch { }
}
function taskKey(file) { return [uploadPath, file.name, file.size, file.lastModified].join('\u001f'); }
function belongsToShare(task) { return !task.scope || task.scope === currentShare; }
function newUploadId() {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), byte => byte.toString(16).padStart(2, '0')).join('');
}
function percent(task) { return task.size === 0 ? 100 : Math.min(100, (task.progress ?? task.offset) / task.size * 100); }
function confirmedPercent(task) {
  return task.size === 0 ? 100 : Math.floor(task.offset / task.size * 10000) / 100;
}
function taskMessage(task) {
  if (task.state === 'done') return `已完成 · ${uploadSize(task.size)}`;
  if (task.state === 'uploading') {
    const saved = `已保存 ${uploadSize(task.offset)} / ${uploadSize(task.size)} · ${confirmedPercent(task)}%`;
    const activity = activeUploads.get(task.key);
    if (!activity?.speed) return `上传中 · ${saved}`;
    return `${saved} · ${uploadSize(activity.speed)}/秒 · 约 ${uploadTime((task.size - task.offset) / activity.speed)}`;
  }
  if (task.state === 'retry') return `传输暂时中断，自动重试中 · 已保存 ${confirmedPercent(task)}%`;
  if (task.state === 'queued') return `等待上传 · 已保存 ${confirmedPercent(task)}%`;
  if (task.state === 'offline') return `等待网络恢复 · 已保存 ${confirmedPercent(task)}%`;
  if (task.state === 'failed') return task.error || '上传失败';
  return `已保存进度 ${confirmedPercent(task)}% · 选择原文件继续`;
}
function uploadSize(bytes) {
  if (bytes < 1024) return `${Math.round(bytes)} B`;
  const unit = Math.min(3, Math.floor(Math.log(bytes) / Math.log(1024)));
  return `${(bytes / 1024 ** unit).toFixed(1)} ${['B', 'KiB', 'MiB', 'GiB'][unit]}`;
}
function uploadTime(seconds) {
  if (seconds < 60) return `${Math.ceil(seconds)} 秒`;
  if (seconds < 3600) return `${Math.ceil(seconds / 60)} 分钟`;
  return `${Math.floor(seconds / 3600)} 小时 ${Math.ceil(seconds % 3600 / 60)} 分钟`;
}
function updateUploadRow(task) {
  const view = uploadRows.get(task.key);
  if (!view) return;
  const message = taskMessage(task);
  if (view.message.textContent !== message) view.message.textContent = message;
  view.progress.value = percent(task);
}
function renderUploads() {
  status.replaceChildren();
  uploadRows.clear();
  const visible = uploadTasks.filter(task => task.path === uploadPath && belongsToShare(task));
  const unfinished = visible.filter(task => task.state !== 'done').length;
  uploadSummary.textContent = unfinished ? `上传文件 · ${unfinished} 项未完成` : '上传文件';
  for (const task of visible) {
    const row = document.createElement('li');
    row.className = 'uploadTask';
    const name = document.createElement('strong');
    name.textContent = task.name;
    const message = document.createElement('span');
    message.textContent = taskMessage(task);
    const progress = document.createElement('progress');
    progress.max = 100;
    progress.value = percent(task);
    const actions = document.createElement('span');
    actions.className = 'uploadTaskActions';
    const primary = document.createElement('button');
    primary.type = 'button';
    primary.textContent = activeUploads.has(task.key) || queuedUploads.has(task.key)
      ? '暂停' : task.state === 'done' ? '清除记录' : '选择文件继续';
    primary.addEventListener('click', () => {
      if (activeUploads.has(task.key) || queuedUploads.has(task.key)) pauseUpload(task);
      else if (task.state === 'done') removeUpload(task);
      else { resumeSelection = task.key; pick.click(); }
    });
    actions.append(primary);
    if (task.state === 'done') {
      const checksum = document.createElement('button');
      checksum.type = 'button';
      checksum.textContent = '校验文件';
      checksum.addEventListener('click', () => openChecksum(task.path, task.name));
      actions.append(checksum);
    } else {
      const remove = document.createElement('button');
      remove.type = 'button';
      remove.textContent = '取消';
      remove.addEventListener('click', () => removeUpload(task));
      actions.append(remove);
    }
    row.append(name, message, progress, actions);
    status.append(row);
    uploadRows.set(task.key, { message, progress });
  }
}
function pauseUpload(task) {
  queuedUploads.delete(task.key);
  const activity = activeUploads.get(task.key);
  if (activity) {
    activity.stopped = true;
    activity.controller?.abort();
    activity.xhr?.abort();
    activeUploads.delete(task.key);
  }
  task.state = 'paused';
  task.progress = task.offset;
  task.updated = Date.now();
  saveUploads();
  renderUploads();
  startQueuedUploads();
}
async function removeUpload(task) {
  pauseUpload(task);
  if (task.id) {
    try { await uploadRequest('cancel', { path: task.path, id: task.id }, null); }
    catch (error) {
      task.state = 'failed';
      task.error = '无法清理服务器上的未完成文件，请稍后重试取消。';
      saveUploads(); renderUploads();
      return;
    }
  }
  uploadTasks = uploadTasks.filter(item => item !== task);
  saveUploads(); renderUploads();
}
async function uploadRequest(action, parameters, activity, body) {
  const query = new URLSearchParams(parameters);
  const controller = new AbortController();
  if (activity) activity.controller = controller;
  const timer = setTimeout(() => controller.abort(), 30000);
  try {
    const response = await fetch('/_kutu/upload/' + action + '?' + query, {
      method: 'POST', headers: { 'X-Kutu-Upload-Token': uploadToken }, signal: controller.signal, body
    });
    if (!response.ok) {
      const message = await response.text();
      const error = new Error(message || `服务器返回 ${response.status}`);
      error.permanent = response.status >= 400 && response.status < 500 && ![408, 412, 423, 429].includes(response.status);
      if (response.status === 403) error.message = '分享服务可能已重启。请刷新网页，再选择原文件继续。';
      throw error;
    }
    return response.status === 204 ? null : await response.json();
  } finally {
    clearTimeout(timer);
    if (activity?.controller === controller) activity.controller = null;
  }
}
async function verifyOriginal(task, file, activity) {
  const length = Math.min(task.offset, 16 * 1024);
  const tail = Math.max(length, task.offset - length);
  const positions = tail < task.offset ? [0, tail] : [0];
  for (const offset of positions) {
    let bytes;
    try { bytes = await file.slice(offset, Math.min(task.offset, offset + length)).arrayBuffer(); }
    catch {
      const error = new Error('发送端无法读取所选文件，请确认原文件可完整读取后继续。');
      error.permanent = true;
      throw error;
    }
    if (activity.stopped) return;
    await uploadRequest('verify', { path: task.path, id: task.id, offset }, activity, bytes);
  }
}
async function sendChunk(task, file, activity, chunkSize) {
  const start = task.offset;
  const end = Math.min(file.size, start + chunkSize);
  const transfer = task.compatible ? 'compatible' : 'binary';
  const reportFailure = reason => {
    if (activity.stopped) return;
    const query = new URLSearchParams({ path: task.path, id: task.id, offset: start,
      length: end - start, transfer, reason });
    fetch('/_kutu/upload/diagnostic?' + query, {
      method: 'POST', headers: { 'X-Kutu-Upload-Token': uploadToken }, keepalive: true
    }).catch(() => {});
  };
  let bytes;
  try {
    // Read the slice explicitly so a source-file error does not look like a network reset.
    bytes = await file.slice(start, end).arrayBuffer();
    if (bytes.byteLength !== end - start) throw new Error('Incomplete file read');
  } catch {
    reportFailure('source-read');
    const error = new Error(`发送端无法读取原文件（约 ${(start / 1024 / 1024).toFixed(2)} MiB 处）。请确认原文件可完整读取，再选择文件继续。`);
    error.permanent = true;
    throw error;
  }
  if (activity.stopped) return;
  const query = new URLSearchParams({ path: task.path, id: task.id, offset: start });
  let payload = bytes;
  if (task.compatible) {
    const data = new Uint8Array(bytes);
    let binary = '';
    for (let i = 0; i < data.length; i += 8192) {
      binary += String.fromCharCode(...data.subarray(i, i + 8192));
    }
    try { payload = btoa(binary); }
    catch (error) { reportFailure('prepare'); throw error; }
    query.set('encoding', 'base64');
  }
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    activity.xhr = xhr;
    xhr.open('POST', '/_kutu/upload/chunk?' + query);
    xhr.setRequestHeader('X-Kutu-Upload-Token', uploadToken);
    xhr.setRequestHeader('Content-Type', task.compatible ? 'text/plain; charset=utf-8' : 'application/octet-stream');
    let idleTimer;
    let timedOut = false;
    const resetIdleTimer = () => {
      clearTimeout(idleTimer);
      idleTimer = setTimeout(() => { timedOut = true; xhr.abort(); }, 60000);
    };
    xhr.upload.onprogress = event => {
      resetIdleTimer();
      if (event.lengthComputable && event.total > 0) {
        task.progress = start + Math.floor((end - start) * event.loaded / event.total);
        updateUploadRow(task);
      }
    };
    xhr.onload = () => {
      clearTimeout(idleTimer);
      activity.xhr = null;
      if (xhr.status === 200) {
        try { resolve(JSON.parse(xhr.responseText)); }
        catch (error) { reportFailure('response'); reject(error); }
      }
      else {
        const error = new Error(xhr.responseText || `服务器返回 ${xhr.status}`);
        error.permanent = xhr.status >= 400 && xhr.status < 500 && ![408, 412, 423, 429].includes(xhr.status);
        if (xhr.status === 403) error.message = '分享服务或文件权限已变化，请刷新网页后重试。';
        error.adjustChunkSize = [413, 502, 504].includes(xhr.status);
        if (xhr.status === 413 && chunkSize > minimumUploadChunkSize) error.permanent = false;
        reportFailure('response');
        reject(error);
      }
    };
    const rejectTransport = (reason, message) => {
      clearTimeout(idleTimer);
      activity.xhr = null;
      reportFailure(reason);
      const error = new Error(message);
      error.adjustChunkSize = true;
      reject(error);
    };
    xhr.onerror = () => rejectTransport('network', '网络中断');
    xhr.onabort = () => {
      if (timedOut) { rejectTransport('timeout', '长时间未收到传输进度'); return; }
      clearTimeout(idleTimer);
      activity.xhr = null;
      reject(new Error('上传已暂停'));
    };
    resetIdleTimer();
    try { xhr.send(payload); }
    catch (error) { clearTimeout(idleTimer); activity.xhr = null; reject(error); }
  });
}
function sleep(ms) { return new Promise(resolve => setTimeout(resolve, ms)); }
async function runUpload(task, file) {
  if (activeUploads.has(task.key)) return;
  const activity = { stopped: false, xhr: null, controller: null };
  activeUploads.set(task.key, activity);
  let failures = 0;
  let originalVerified = false;
  while (!activity.stopped) {
    try {
      task.state = 'uploading'; task.error = '';
      renderUploads();
      const session = await uploadRequest('session', {
        path: task.path, name: task.name, size: task.size, modified: task.modified, id: task.id || ''
      }, activity);
      if (activity.stopped) break;
      if (!/^[0-9a-f]{32}$/.test(session.id) || (task.id && session.id !== task.id) || !Number.isSafeInteger(session.offset) ||
          session.offset < 0 || session.offset > file.size || (session.complete && session.offset !== file.size))
        throw new Error('服务器返回了无效的续传位置。');
      task.id = session.id;
      task.offset = session.offset;
      if (session.preferCompatible && !task.compatible) {
        task.compatible = true;
        task.chunkSize = compatibleChunkSize;
      }
      task.progress = task.offset;
      task.updated = Date.now();
      saveUploads(); renderUploads();
      if (!originalVerified && !session.complete && task.offset > 0) await verifyOriginal(task, file, activity);
      originalVerified = true;
      let lastSave = task.updated;
      let sampleTime = lastSave;
      let sampleOffset = task.offset;
      if (!session.complete) {
        while (task.offset < file.size && !activity.stopped) {
          const chunkSize = task.chunkSize || uploadChunkSize;
          let result;
          try {
            result = await sendChunk(task, file, activity, chunkSize);
            if (!activity.stopped && result?.offset !== Math.min(file.size, task.offset + chunkSize))
              throw new Error('服务器确认的分块位置不正确。');
          } catch (error) {
            if (!activity.stopped && error.adjustChunkSize) {
              if (!task.compatible && chunkSize <= minimumUploadChunkSize) {
                task.compatible = true;
                task.chunkSize = compatibleChunkSize;
              } else {
                task.chunkSize = Math.max(minimumUploadChunkSize, Math.floor(chunkSize / 4));
              }
              activity.stableChunks = 0;
              activity.stableBytes = 0;
            }
            throw error;
          }
          if (activity.stopped) break;
          activity.stableChunks = (activity.stableChunks || 0) + 1;
          activity.stableBytes = (activity.stableBytes || 0) + result.offset - task.offset;
          const maxChunkSize = task.compatible ? compatibleChunkSize : uploadChunkSize;
          if (activity.stableChunks >= 4 && chunkSize < maxChunkSize) {
            task.chunkSize = Math.min(maxChunkSize, chunkSize * 2);
            activity.stableChunks = 0;
            activity.stableBytes = 0;
          } else if (task.compatible && activity.stableBytes >= 4 * 1024 * 1024) {
            task.compatible = false;
            activity.stableChunks = 0;
            activity.stableBytes = 0;
          }
          task.offset = result.offset;
          task.progress = task.offset;
          task.updated = Date.now();
          failures = 0;
          if (task.updated - sampleTime >= 750) {
            const rate = (task.offset - sampleOffset) * 1000 / (task.updated - sampleTime);
            activity.speed = activity.speed ? activity.speed * 0.6 + rate * 0.4 : rate;
            sampleTime = task.updated;
            sampleOffset = task.offset;
          }
          if (task.updated - lastSave >= 1000) {
            saveUploads();
            lastSave = task.updated;
          }
          updateUploadRow(task);
        }
        if (activity.stopped) break;
        await uploadRequest('finish', { path: task.path, id: task.id }, activity);
      }
      if (activity.stopped) break;
      task.state = 'done'; task.progress = task.size; task.offset = task.size;
      task.updated = Date.now();
      activeUploads.delete(task.key);
      saveUploads(); renderUploads();
      return;
    } catch (error) {
      if (activity.stopped) break;
      if (error.permanent) {
        task.state = 'failed'; task.error = error.message;
        activeUploads.delete(task.key);
        saveUploads(); renderUploads();
        return;
      }
      failures++;
      activity.speed = 0;
      if (typeof navigator !== 'undefined' && navigator.onLine === false) {
        task.state = 'offline';
        task.progress = task.offset;
        saveUploads(); renderUploads();
        while (!activity.stopped && navigator.onLine === false) await sleep(1000);
        if (!activity.stopped) failures--;
        continue;
      }
      if (failures >= 8) {
        task.state = 'failed';
        task.error = `多次重试未能继续。已保存 ${confirmedPercent(task)}%，可选择原文件继续。`;
        activeUploads.delete(task.key);
        saveUploads(); renderUploads();
        return;
      }
      task.state = 'retry'; task.progress = task.offset;
      saveUploads();
      renderUploads();
      await sleep(Math.min(30000, 750 * 2 ** Math.min(failures, 6)));
    }
  }
  if (activeUploads.get(task.key) === activity) activeUploads.delete(task.key);
}
function startQueuedUploads() {
  while (queuedUploads.size && activeUploads.size < maxActiveUploads) {
    const [key, { task, file }] = queuedUploads.entries().next().value;
    queuedUploads.delete(key);
    runUpload(task, file).catch(error => {
      activeUploads.delete(key);
      task.state = 'failed';
      task.error = error.message || '上传失败，请选择原文件继续。';
      saveUploads(); renderUploads();
    }).finally(startQueuedUploads);
  }
}
function uploadFiles(files) {
  if (!files || !files.length) return;
  const selected = [...files];
  if (resumeSelection && (selected.length !== 1 || taskKey(selected[0]) !== resumeSelection)) {
    const task = uploadTasks.find(item => item.key === resumeSelection);
    if (task) { task.state = 'failed'; task.error = '请选择这条记录对应的原文件。'; saveUploads(); renderUploads(); }
    resumeSelection = undefined;
    pick.value = '';
    return;
  }
  resumeSelection = undefined;
  for (const file of selected) {
    const key = taskKey(file);
    let task = uploadTasks.find(item => item.key === key && belongsToShare(item));
    if (!task) {
      task = { key, scope: currentShare, path: uploadPath, name: file.name, size: file.size,
        modified: file.lastModified, id: newUploadId(), offset: 0, state: 'paused', updated: Date.now() };
      uploadTasks.push(task);
    }
    if (task.state === 'done' || activeUploads.has(key) || queuedUploads.has(key)) continue;
    task.scope = currentShare;
    if (file.size > 10 * 1024 * 1024 * 1024) {
      task.state = 'failed';
      task.error = '文件超过 10 GB 上限。';
      saveUploads();
      continue;
    }
    if (task.offset > 0) task.chunkSize = Math.min(task.chunkSize || uploadChunkSize, 1024 * 1024);
    task.state = 'queued';
    queuedUploads.set(key, { task, file });
  }
  pick.value = '';
  saveUploads();
  startQueuedUploads();
  renderUploads();
}
document.addEventListener('click', event => {
  if (uploadPanel.open && !uploadPanel.contains(event.target)) uploadPanel.open = false;
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && uploadPanel.open) {
    event.preventDefault();
    uploadPanel.open = false;
    uploadPanel.querySelector('summary').focus();
  }
});
document.getElementById('choose').addEventListener('click', () => { resumeSelection = undefined; pick.click(); });
pick.addEventListener('cancel', () => { resumeSelection = undefined; });
pick.addEventListener('change', () => uploadFiles(pick.files));
drop.addEventListener('dragover', event => {
  event.preventDefault();
  drop.classList.add('over');
});
drop.addEventListener('dragleave', () => drop.classList.remove('over'));
drop.addEventListener('drop', event => {
  event.preventDefault();
  drop.classList.remove('over');
  uploadFiles(event.dataTransfer.files);
});
renderUploads();
