(() => {
  const token = document.querySelector('meta[name="kutu-token"]').content;
  const form = document.getElementById('entry-form');
  const status = document.getElementById('write-status');
  const entries = document.getElementById('entries');
  const search = document.getElementById('search');
  const count = document.getElementById('count');
  const pageLabel = document.getElementById('page-label');
  const previous = document.getElementById('previous');
  const next = document.getElementById('next');
  const refresh = document.getElementById('refresh');
  let page = 1;
  let total = 0;
  let searchTimer;

  async function copyText(value) {
    try {
      if (navigator.clipboard?.writeText) { await navigator.clipboard.writeText(value); return; }
      throw new Error('clipboard unavailable');
    } catch {
      const input = document.createElement('textarea');
      input.value = value;
      input.style.position = 'fixed';
      input.style.opacity = '0';
      document.body.appendChild(input);
      input.select();
      const copied = document.execCommand('copy');
      input.remove();
      if (!copied) throw new Error('copy failed');
    }
  }

  function render(items) {
    entries.replaceChildren();
    if (!items.length) {
      const empty = document.createElement('div');
      empty.className = 'empty';
      empty.textContent = search.value.trim() ? '没有找到匹配的词条。' : '还没有词条，先写入第一条吧。';
      entries.appendChild(empty);
      return;
    }
    for (const item of items) {
      const article = document.createElement('article');
      article.className = 'entry';
      const head = document.createElement('div');
      head.className = 'entry-head';
      const left = document.createElement('div');
      const title = document.createElement('div');
      title.className = 'entry-title';
      title.textContent = item.title;
      const meta = document.createElement('div');
      meta.className = 'entry-meta';
      meta.textContent = `${new Date(item.createdUtc).toLocaleString()} · 设备 ${item.deviceId.slice(0, 8)} · ${item.sourceIp}`;
      left.append(title, meta);
      const copy = document.createElement('button');
      copy.type = 'button';
      copy.className = 'copy';
      copy.textContent = '复制内容';
      copy.addEventListener('click', async () => {
        try { await copyText(item.body); copy.textContent = '已复制'; }
        catch { copy.textContent = '复制失败，请手动选择文字'; }
      });
      head.append(left, copy);
      const body = document.createElement('div');
      body.className = 'entry-body';
      body.textContent = item.body;
      article.append(head, body);
      entries.appendChild(article);
    }
  }

  async function load() {
    try {
      const response = await fetch(`/api/items?page=${page}&q=${encodeURIComponent(search.value.trim())}`, {cache: 'no-store'});
      if (!response.ok) throw new Error('load failed');
      const result = await response.json();
      total = result.total;
      render(result.items);
      count.textContent = `共 ${total} 条，按最新写入排序`;
      pageLabel.textContent = `第 ${page} / ${Math.max(1, Math.ceil(total / 20))} 页`;
      previous.disabled = page <= 1;
      next.disabled = page * 20 >= total;
    } catch {
      entries.textContent = '读取失败，请检查共享是否仍在运行。';
    }
  }

  form.addEventListener('submit', async event => {
    event.preventDefault();
    const submit = document.getElementById('submit');
    submit.disabled = true;
    status.textContent = '正在保存…';
    try {
      const response = await fetch('/api/items', {
        method: 'POST', headers: {'Content-Type': 'application/json', 'X-Kutu-Token': token},
        body: JSON.stringify({title: document.getElementById('title').value, body: document.getElementById('body').value})
      });
      if (!response.ok) throw new Error(await response.text());
      form.reset();
      status.textContent = '已写入，其他电脑现在也能看到。';
      page = 1;
      await load();
    } catch (error) { status.textContent = `写入失败：${error.message}`; }
    finally { submit.disabled = false; }
  });
  search.addEventListener('input', () => { clearTimeout(searchTimer); searchTimer = setTimeout(() => {page = 1; load();}, 200); });
  previous.addEventListener('click', () => { if (page > 1) { page--; load(); } });
  next.addEventListener('click', () => { if (page * 20 < total) { page++; load(); } });
  refresh.addEventListener('click', load);
  load();
})();
