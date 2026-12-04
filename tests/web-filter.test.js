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
  reset: control(),
  pick: control(),
  drop: { ...control(), classList: { add() {}, remove() {} } },
  uploadStatus: { append() {} },
  uploadPanel: { open: false, contains(target) { return target === this.inside; }, inside: {}, querySelector() { return this.summary; }, summary: { focus() { this.focused = true; } } },
  choose: control()
};
const document = {
  events: {},
  addEventListener(name, callback) { this.events[name] = callback; },
  querySelectorAll: () => [thumbnail, previewAction, previewTrigger],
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
