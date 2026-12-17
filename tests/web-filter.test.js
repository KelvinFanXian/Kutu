const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

function control(value = '') {
  return {
    value,
    hidden: false,
    disabled: false,
    textContent: '',
    children: [],
    append(...children) { this.children.push(...children); },
    replaceChildren() { this.children = []; },
    events: {},
    addEventListener(name, callback) { this.events[name] = callback; }
  };
}

const today = Date.now();
const rows = [
  { dataset: { name: '示例子目录', kind: 'folder', time: String(today - 90 * 86400000), size: '0' } },
  ...Array.from({ length: 60 }, (_, index) => ({
    dataset: {
      name: `文件-${String(index + 1).padStart(2, '0')}.txt`,
      kind: index === 59 ? 'image' : 'document',
      time: String(today - (index + 1) * 86400000),
      size: String(index + 1)
    }
  }))
];
for (const row of rows) {
  row.hidden = false;
  row.time = { textContent: '' };
  row.querySelector = () => row.time;
}

const entries = {
  children: [...rows],
  querySelectorAll: () => rows,
  append(row) {
    this.children = this.children.filter(item => item !== row);
    this.children.push(row);
  },
  scrollIntoView() {}
};
const previewRow = rows[60];
Object.assign(previewRow.dataset, {
  previewKind: 'image', previewUrl: '/_kutu/preview?path=picture.png', download: '/picture.png'
});
const thumbnail = { ...control(), dataset: { preview: '/_kutu/preview?path=picture.png' }, closest: () => previewRow };
const previewAction = { ...control(), closest: () => previewRow };
const previewTrigger = { ...control(), closest: () => previewRow, focus() { this.focused = true; } };
const shareButton = { ...control(), closest: () => previewRow };
previewRow.querySelector = selector => selector === 'time' ? previewRow.time
  : selector === '.thumbButton' ? thumbnail : { href: '/picture.png' };
const stored = new Map();
const localStorage = {
  getItem: key => stored.get(key) ?? null,
  setItem: (key, value) => stored.set(key, value)
};
const elements = {
  entries,
  search: control(),
  kind: control('all'),
  timeFilter: control('today'),
  sort: control('recent'),
  dateRange: control(),
  dateFrom: control(),
  dateTo: control(),
  dateError: control(),
  resultCount: control(),
  empty: control(),
  pageSize: control('10'),
  prevPage: control(),
  nextPage: control(),
  pageInfo: control(),
  previewDialog: { ...control(), showModal() { this.open = true; }, close() { this.open = false; } },
  previewImage: { ...control(), removeAttribute() {} },
  previewFrame: { ...control(), removeAttribute() {} },
  previewText: control(),
  previewAudio: { ...control(), removeAttribute() {}, pause() {} },
  previewVideo: { ...control(), removeAttribute() {}, pause() {} },
  previewStatus: control(),
  previewTitle: control(),
  downloadPreview: control(),
  closePreview: control(),
  shareDialog: { ...control(), showModal() { this.open = true; }, close() { this.open = false; } },
  shareUrl: { ...control(), focus() {}, select() { this.selected = true; } },
  shareToast: control(),
  closeShare: control(),
  checksumDialog: { ...control(), showModal() { this.open = true; }, close() { this.open = false; } },
  checksumTitle: control(),
  checksumMessage: control(),
  checksumValue: control(),
  checksumExpected: control(),
  previewChecksum: control(),
  closeChecksum: control(),
  reset: control(),
  pick: control(),
  drop: { ...control(), classList: { add() {}, remove() {} } },
  uploadStatus: control(),
  uploadSummary: control(),
  uploadPanel: { open: false, contains(target) { return target === this.inside; }, inside: {}, querySelector() { return this.summary; }, summary: { focus() { this.focused = true; } } },
  choose: control()
};
const document = {
  events: {},
  addEventListener(name, callback) { this.events[name] = callback; },
  querySelectorAll: selector => selector === '.shareAction' ? [shareButton] : [thumbnail, previewAction, previewTrigger],
  getElementById: id => {
    assert.ok(elements[id], `missing element ${id}`);
    return elements[id];
  },
  createElement: () => control()
};
const source = fs.readFileSync(path.join(__dirname, '..', 'Features', 'FileShare', 'Web', 'directory.js'), 'utf8');
vm.runInNewContext(source, { document, localStorage, Intl, Date, Number, Set, URLSearchParams, AbortController });

assert.equal(rows.filter(row => !row.hidden).length, 1);
assert.equal(elements.timeFilter.value, 'today');
assert.equal(elements.pageSize.value, '10');
assert.equal(elements.pageInfo.textContent, '第 1 / 1 页');
assert.equal(entries.children[0].dataset.kind, 'folder');

elements.timeFilter.value = 'all';
elements.timeFilter.events.change();
assert.equal(rows.filter(row => !row.hidden).length, 10);
assert.equal(elements.pageInfo.textContent, '第 1 / 7 页');
assert.equal(elements.prevPage.disabled, true);
assert.equal(elements.nextPage.disabled, false);
assert.equal(entries.children[1].dataset.name, '文件-01.txt');

elements.nextPage.events.click();
assert.equal(elements.pageInfo.textContent, '第 2 / 7 页');
assert.equal(rows.filter(row => !row.hidden).length, 10);
assert.equal(rows[1].hidden, true);
assert.equal(rows[11].hidden, false);

elements.search.value = '文件-60';
elements.search.events.input();
assert.equal(elements.pageInfo.textContent, '第 1 / 1 页');
assert.equal(rows.filter(row => !row.hidden).length, 1);
assert.equal(rows[60].hidden, false);

elements.search.value = '';
elements.kind.value = 'image';
elements.kind.events.change();
assert.equal(rows.filter(row => !row.hidden).length, 1);
assert.equal(rows[60].hidden, false);

elements.kind.value = 'all';
elements.timeFilter.value = 'today';
elements.timeFilter.events.change();
assert.equal(rows.filter(row => !row.hidden).length, 1);
assert.equal(rows[0].hidden, false);

elements.timeFilter.value = 'custom';
elements.dateFrom.value = '2026-11-20';
elements.dateTo.value = '2026-11-10';
elements.dateTo.events.change();
assert.equal(elements.dateError.hidden, false);

elements.reset.events.click();
assert.equal(elements.pageInfo.textContent, '第 1 / 7 页');
assert.equal(rows.filter(row => !row.hidden).length, 10);
assert.equal(elements.timeFilter.value, 'all');
assert.equal(JSON.parse(stored.get('kutu.file-list.preferences.v1')).timeFilter, 'all');

elements.pageSize.value = '25';
elements.pageSize.events.change();
assert.equal(elements.pageInfo.textContent, '第 1 / 3 页');
assert.equal(rows.filter(row => !row.hidden).length, 25);

elements.kind.value = 'image';
elements.kind.events.change();
elements.timeFilter.value = 'custom';
elements.timeFilter.events.change();
elements.dateFrom.value = '2026-11-20';
elements.dateFrom.events.change();
elements.dateTo.value = '2026-11-27';
elements.dateTo.events.change();
elements.sort.value = 'name';
elements.sort.events.change();
const saved = JSON.parse(stored.get('kutu.file-list.preferences.v1'));
assert.equal(saved.kind, 'image');
assert.equal(saved.timeFilter, 'custom');
assert.equal(saved.pageSize, '25');
assert.equal(saved.sort, 'name');
assert.equal(saved.dateFrom, '2026-11-20');
assert.equal(saved.dateTo, '2026-11-27');
elements.kind.value = 'all';
elements.timeFilter.value = 'today';
elements.pageSize.value = '10';
elements.sort.value = 'recent';
elements.dateFrom.value = '';
elements.dateTo.value = '';
vm.runInNewContext(source, { document, localStorage, Intl, Date, Number, Set, URLSearchParams, AbortController });
assert.equal(elements.kind.value, 'image');
assert.equal(elements.timeFilter.value, 'custom');
assert.equal(elements.pageSize.value, '25');
assert.equal(elements.sort.value, 'name');
assert.equal(elements.dateFrom.value, '2026-11-20');
assert.equal(elements.dateTo.value, '2026-11-27');

previewAction.events.click();
assert.equal(elements.previewDialog.open, true);
assert.equal(elements.previewTitle.textContent, previewRow.dataset.name);
assert.equal(elements.previewImage.src, '/_kutu/preview?path=picture.png');
assert.equal(elements.downloadPreview.href, '/picture.png');
elements.closePreview.events.click();
assert.equal(elements.previewDialog.open, false);
previewRow.dataset.previewKind = 'pdf';
previewTrigger.events.click();
assert.equal(elements.previewFrame.src, previewRow.dataset.previewUrl);
assert.equal(elements.previewFrame.hidden, false);
assert.equal(elements.previewImage.hidden, true);
previewRow.dataset.previewKind = 'none';
previewTrigger.events.click();
assert.equal(elements.previewStatus.hidden, false);
assert.match(elements.previewStatus.textContent, /暂不能/);

elements.uploadPanel.open = true;
document.events.click({ target: elements.uploadPanel.inside });
assert.equal(elements.uploadPanel.open, true);
document.events.click({ target: {} });
assert.equal(elements.uploadPanel.open, false);
elements.uploadPanel.open = true;
let prevented = false;
document.events.keydown({ key: 'Escape', preventDefault() { prevented = true; } });
assert.equal(elements.uploadPanel.open, false);
assert.equal(prevented, true);
assert.equal(elements.uploadPanel.summary.focused, true);

console.log('PASS: filters, preferences, preview and upload panel dismissal');

async function checkUploadResume() {
  const mib = 1024 * 1024;
  const size = 11 * mib;
  const file = { name: 'backup.trn', size, lastModified: 123,
    slice: (start, end) => ({ arrayBuffer: async () => ({ start, end, byteLength: end - start }) }) };
  const sent = [];
  let confirmed = 0;
  const response = value => ({ ok: true, status: 200, json: async () => value });
  const context = {
    document, localStorage, Intl, Date, Number, Set, URLSearchParams, AbortController,
    uploadPath: '', uploadToken: 'test-token', crypto: require('node:crypto').webcrypto,
    setTimeout: (callback, delay) => delay === 30000 ? 0 : setTimeout(callback, 0), clearTimeout,
    fetch: async (url, options) => {
      assert.equal(options.headers['X-Kutu-Upload-Token'], 'test-token');
      const request = new URL(url, 'http://kutu.test');
      return response({ id: request.searchParams.get('id'), offset: confirmed, complete: false });
    },
    XMLHttpRequest: class {
      upload = {};
      open(_method, url) { this.offset = Number(new URL(url, 'http://kutu.test').searchParams.get('offset')); }
      setRequestHeader() {}
      send(chunk) {
        assert.equal(chunk.start, this.offset);
        sent.push([chunk.start, chunk.end - chunk.start]);
        if (sent.length === 1) {
          confirmed = chunk.end; // server saved the block but the reply was lost
          this.onerror();
          return;
        }
        assert.equal(chunk.start, confirmed);
        if (chunk.end - chunk.start > mib / 2) { this.onerror(); return; }
        confirmed = chunk.end;
        this.status = 200;
        this.responseText = JSON.stringify({ offset: confirmed });
        this.onload();
      }
    }
  };
  const task = { key: ['', file.name, size, 123].join('\u001f'), path: '', name: file.name,
    size, modified: 123, id: 'a'.repeat(32), offset: 0, progress: size, state: 'retry', updated: Date.now() };
  stored.set('kutu.upload.tasks.v1', JSON.stringify([task]));
  vm.runInNewContext(source, { ...context });
  assert.match(elements.uploadStatus.children[0].children[1].textContent, /已保存进度 0%/);
  elements.pick.files = [file];
  elements.pick.events.change();
  for (let attempt = 0; attempt < 30; attempt++) {
    if (JSON.parse(stored.get('kutu.upload.tasks.v1'))[0].state === 'done') break;
    await new Promise(resolve => setTimeout(resolve, 5));
  }
  assert.deepEqual(sent.slice(0, 3), [[0, 8 * mib], [8 * mib, 2 * mib], [8 * mib, mib / 2]]);
  assert.equal(confirmed, size);
  assert.equal(JSON.parse(stored.get('kutu.upload.tasks.v1'))[0].state, 'done');
  vm.runInNewContext(source, { ...context });
  assert.match(elements.uploadStatus.children[0].children[1].textContent, /已完成/);
  console.log('PASS: upload list survives refresh, resumes after a lost response and shrinks failed chunks');

  const tail = Uint8Array.of(0, 255, 13);
  const savedOffset = 99434496;
  const tailFile = { name: file.name, size: savedOffset + tail.length, lastModified: file.lastModified,
    slice: (start, end) => {
      if (end <= savedOffset) return { arrayBuffer: async () => new ArrayBuffer(end - start) };
      assert.deepEqual([start, end], [savedOffset, savedOffset + tail.length]);
      return { arrayBuffer: async () => tail.buffer };
    } };
  stored.set('kutu.upload.tasks.v1', JSON.stringify([{
    ...task, key: ['', tailFile.name, tailFile.size, tailFile.lastModified].join('\u001f'),
    size: tailFile.size, offset: savedOffset
  }]));
  vm.runInNewContext(source, { ...context, btoa,
    fetch: async (url, options) => {
      if (url.includes('/verify?')) {
        assert.equal(options.body.byteLength, 16 * 1024);
        return { ok: true, status: 204 };
      }
      return response({ id: task.id, offset: savedOffset, preferCompatible: true });
    },
    XMLHttpRequest: class {
      upload = {};
      open(_method, url) {
        const query = new URL(url, 'http://kutu.test').searchParams;
        assert.equal(query.get('encoding'), 'base64');
        assert.equal(Number(query.get('offset')), savedOffset);
      }
      setRequestHeader() {}
      send(payload) {
        assert.equal(typeof payload, 'string', 'the wire body must be Base64 text');
        assert.equal(payload, 'AP8N');
        assert.deepEqual([...Buffer.from(payload, 'base64')], [...tail]);
        this.status = 200;
        this.responseText = JSON.stringify({ offset: tailFile.size });
        this.onload();
      }
    }
  });
  elements.pick.files = [tailFile];
  elements.pick.events.change();
  for (let attempt = 0; attempt < 30; attempt++) {
    if (JSON.parse(stored.get('kutu.upload.tasks.v1'))[0].state === 'done') break;
    await new Promise(resolve => setTimeout(resolve, 5));
  }
  assert.equal(JSON.parse(stored.get('kutu.upload.tasks.v1'))[0].state, 'done');
  console.log('PASS: compatibility upload resumes using the saved byte offset');

  stored.delete('kutu.upload.tasks.v1');
  const started = [];
  const waiting = new Map();
  vm.runInNewContext(source, { ...context,
    fetch: async url => {
      const request = new URL(url, 'http://kutu.test');
      const id = request.searchParams.get('id');
      const name = request.searchParams.get('name');
      if (!name) return response({ id, complete: true });
      started.push(name);
      return new Promise(resolve => waiting.set(name, () => resolve(response({ id, offset: 0, complete: false }))));
    }
  });
  elements.pick.files = ['a.txt', 'b.txt', 'c.txt'].map(name => ({ name, size: 0, lastModified: 125 }));
  elements.pick.events.change();
  assert.deepEqual(started, ['a.txt', 'b.txt']);
  assert.equal(JSON.parse(stored.get('kutu.upload.tasks.v1')).find(task => task.name === 'c.txt').state, 'queued');
  waiting.get('a.txt')();
  await new Promise(resolve => setTimeout(resolve, 5));
  assert.deepEqual(started, ['a.txt', 'b.txt', 'c.txt']);
  waiting.get('b.txt')();
  waiting.get('c.txt')();
  console.log('PASS: a multi-file selection starts two transfers and keeps the remaining file queued');
}
async function checkFileShareLink() {
  const shareOrigin = 'http://192.168.24.29:1234';
  const filePath = '/%E5%AD%90%E7%9B%AE%E5%BD%95/a%20%26%20b%23.txt';
  let selectedField;
  let copied;
  const shareDocument = {
    ...document,
    body: { append(field) { selectedField = field; } },
    createElement: () => ({ select() {}, remove() {} }),
    execCommand(command) {
      assert.equal(command, 'copy');
      copied = selectedField.value;
      return true;
    }
  };
  const context = {
    document: shareDocument, localStorage, Intl, Date, Number, Set, URL, URLSearchParams, AbortController,
    shareOrigin, location: { origin: 'https://files.home:8443' }, navigator: {}, setTimeout: () => 1, clearTimeout
  };
  vm.runInNewContext(source, context);
  const previous = previewRow.dataset.download;
  previewRow.dataset.download = filePath;
  await shareButton.events.click();
  assert.equal(copied, shareOrigin + filePath);
  assert.equal(elements.shareToast.textContent, '已复制下载链接');
  shareDocument.execCommand = () => false;
  await shareButton.events.click();
  assert.equal(elements.shareDialog.open, true);
  assert.equal(elements.shareUrl.value, shareOrigin + filePath);
  assert.equal(elements.shareUrl.selected, true);
  elements.shareDialog.close();
  context.shareOrigin = null;
  await shareButton.events.click();
  assert.match(elements.shareToast.textContent, /未找到局域网 IPv4 地址/);
  assert.equal(elements.shareDialog.open, false);
  previewRow.dataset.download = previous;
  console.log('PASS: LAN file link uses the recommended origin, preserves encoded paths, and supports manual copy');
}
checkFileShareLink().then(checkUploadResume).catch(error => { console.error(error); process.exitCode = 1; });
