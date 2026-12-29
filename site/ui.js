const $ = id => document.getElementById(id);
const page = document.body.dataset.page;
const root = document.body.dataset.root;
document.querySelector(`[data-nav="${page}"]`)?.setAttribute('aria-current', 'page');
const systemTheme = matchMedia('(prefers-color-scheme: dark)');
const params = new URLSearchParams(location.search);
let themeChoice = params.get('clawpilotTheme') || params.get('scoutTheme');
try { themeChoice ??= localStorage.getItem('widgetCanvasTheme'); }
catch { /* Storage can be unavailable for downloaded pages. */ }
function setTheme() {
  const dark = themeChoice ? themeChoice === 'dark' : systemTheme.matches;
  document.documentElement.dataset.theme = dark ? 'dark' : 'light';
  const label = `Switch to ${dark ? 'light' : 'dark'} theme`;
  $('theme').title = label;
  $('theme').setAttribute('aria-label', label);
  $('theme').querySelector('use').setAttribute('href', dark ? '#sun' : '#moon');
}
setTheme();
$('theme').hidden = false;
systemTheme.addEventListener('change', setTheme);
$('theme').onclick = () => {
  themeChoice = document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark';
  setTheme();
  try { localStorage.setItem('widgetCanvasTheme', themeChoice); }
  catch { /* The selection still applies to the current page. */ }
};
const recipes = new Map(ideas.map(idea => [idea.id, idea]));
const categories = [...new Set(catalog.map(item => item.category))].sort();
const byKey = new Map(catalog.map(item => [item.key, item]));
function icon(name) {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('class','icon');
  svg.setAttribute('aria-hidden','true');
  const use = document.createElementNS(svg.namespaceURI, 'use');
  use.setAttribute('href', '#' + name);
  svg.append(use);
  return svg;
}
const element = (tag, text, cls) => {
  const el = document.createElement(tag);
  if (text !== undefined) el.textContent = text;
  if (cls) el.className = cls;
  return el;
};
const duration = seconds => [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60]
  .slice(seconds >= 3600 ? 0 : 1).map(n => String(n).padStart(2, '0')).join(':');

function countdown(total, clock, toggle, reset) {
  let left = total, end = 0, timer;
  function tick() {
    if (end) left = Math.max(0, Math.ceil((end - performance.now()) / 1000));
    if (!left) { end = 0; clearInterval(timer); }
    clock.textContent = duration(left);
    const label = end ? 'Pause' : left && left < total ? 'Resume' : 'Start';
    toggle.textContent = label;
  }
  toggle.addEventListener('click', () => {
    clearInterval(timer);
    if (end) { tick(); end = 0; }
    else { end = performance.now() + (left || total) * 1000; timer = setInterval(tick, 250); }
    tick();
  });
  reset.addEventListener('click', () => { clearInterval(timer); end = 0; left = total; tick(); });
  tick();
}

async function copy(text, status = $('copy-status'), manual = $('manual') || $('json'), message = 'Copied. Paste into your agent of choice.') {
  try {
    await navigator.clipboard.writeText(text);
    if (manual.readOnly) manual.hidden = true;
    status.textContent = message;
  } catch {
    manual.hidden = false;
    manual.value = text;
    manual.select();
    status.textContent = 'Clipboard unavailable. Copy the selected text manually.';
  }
}

function draw(host, widget, size = 'desktop', galleryHeading = null) {
  const { kind, card, title, caption, seconds, hours = 6, chart } = widget;
  const details = size !== 'small';
  const flags = { showDetails: details, showImage: details && (widget.plan || chart || ['map','glucose','science'].includes(kind)), canStart:kind === 'timer', running:false, canRefresh:widget.plan?.type === 'mouse' && details };
  const samples = {battery:'78', aqi:'64', storm:'3', sparkline:'0.9241', checks:widget.healthyValue};
  const example = recipes.get(widget.id);
  const fixture = widget.format === 'durationSeconds' ? '24 min' : widget.format ? '4:17 PM' :
    example?.kind === kind && example.field === widget.field ? example.sample : undefined;
  const values = { title, caption, remaining:duration(seconds || 0), startLabel:'Start', range:`Last ${hours} hours`,
    time: kind === 'glucose' ? 'Reading at 3:53 PM' : 'Checked at 3:53 PM', trend:'→ Flat',
    value: fixture ?? (kind === 'glucose' ? '108 mg/dL' : kind === 'status' ? 'HTTP 200' :
      kind === 'rss' ? 'A new telescope brings the night sky into focus' : samples[chart] ?? '42') };
  if (kind === 'science') {
    const sample = scienceSamples[widget.topic];
    const topic = science.find(s => s.topic === widget.topic);
    values.value = sample.value;
    values.detail = sample.detail;
    values.time = [sample.source ?? topic.provider, topic.location?.name ?? 'Redmond, WA'].filter(Boolean).join(' · ');
  }
  if (widget.plan) Object.assign(values, dailySamples[widget.plan.type]);
  if (kind === 'system') {
    values.value = chart === 'cpu-gpu-ram' ? 'CPU 32% · GPU 54% · RAM 63%' : 'CPU 32% · RAM 63%';
    values.time = '10.0 of 16 GiB used · Sample';
  }
  const bind = s => s.replace(/\$\{(\w+)\}/g, (_, k) => values[k]);
  const show = node => node.isVisible !== false && (!node.$when || flags[node.$when.slice(2,-1)]);
  function render(node) {
    const block = element('div');
    if (node.separator) block.classList.add(node.type === 'Column' ? 'column-divider' : 'divided');
    if (node.type === 'TextBlock') {
      block.textContent = bind(node.text);
      if (node.text === '${remaining}') block.setAttribute('role', 'timer');
      const scale = { small:'.8125rem', medium:'1.125rem', large:'1.3rem', extralarge:size === 'small' ? '1.2rem' : size === 'medium' && !galleryHeading ? '1.5rem' : '2rem' };
      block.style.fontSize = scale[node.size?.toLowerCase()] || '1rem';
      if (node.weight?.toLowerCase() === 'bolder') block.style.fontWeight = '650';
      if (node.isSubtle) block.classList.add('muted');
      if (node.color?.toLowerCase() === 'accent') block.classList.add('accent');
      if (['left','right','center'].includes(node.horizontalAlignment?.toLowerCase())) block.style.textAlign = node.horizontalAlignment;
      if (node.fontType?.toLowerCase() === 'monospace') block.style.fontFamily = 'Consolas, monospace';
    } else if (node.type === 'Image') {
      if (node.url === '${image}' && !flags.showImage) return block;
      const alt = bind(node.altText || 'Snapshot');
      if (node.url === '${image}' && kind === 'glucose') {
        const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        svg.setAttribute('viewBox', '0 0 300 86');
        svg.setAttribute('role','img');
        svg.setAttribute('aria-label', `${alt}, synthetic readings ending at 108 mg/dL`);
        const line = document.createElementNS(svg.namespaceURI, 'polyline');
        line.setAttribute('points', Array.from({length:76}, (_,i) => `${4*i},${43+21*Math.sin((75-i)*.17)+10*Math.sin((75-i)*.48)}`).join(' '));
        line.setAttribute('fill','none');
        line.setAttribute('stroke','var(--cp-link)');
        line.setAttribute('stroke-width','2.5');
        svg.append(line);
        block.append(svg);
      } else {
        const img = element('img');
        const url = node.url === '${image}' ? charts[chart] ?? widget.sampleImage ?? sampleMap : node.url;
        const asset = widget.plan && node.url === '${image}' ? `everyday/${widget.plan.type}.png`
          : kind === 'science' && node.url === '${image}' ? `science/${widget.topic}.png`
          : galleryArt[url];
        if (asset) {
          const [width, height] = imageSizes[asset] ?? (widget.plan ? [640,208] : [600,300]);
          img.width = width;
          img.height = height;
          if (galleryHeading && page === 'examples' && $('ideas').childElementCount >= 6) img.loading = 'lazy';
        }
        img.src = asset ? root + asset : url;
        img.alt = alt;
        if (node.url === '${image}' && widget.imageView?.zoom > 1) {
          const { zoom, centerX = 0.5, centerY = 0.5 } = widget.imageView;
          const shift = center => 100 * Math.max(1 - zoom, Math.min(0, 0.5 - center * zoom));
          block.classList.add('image-view');
          img.style.transform = `translate(${shift(centerX)}%, ${shift(centerY)}%) scale(${zoom})`;
        }
        block.append(img);
      }
    } else if (node.type === 'FactSet') {
      for (const fact of node.facts.filter(show)) {
        const row = element('div', undefined, 'row');
        row.append(element('strong', bind(fact.title)), element('span', bind(fact.value)));
        block.append(row);
      }
    } else {
      block.classList.add(node.columns ? 'columns' : 'card-body');
      if (node.width === 'auto') block.style.flex = '0 1 auto';
      if (Number.isInteger(node.width)) block.style.flexGrow = node.width;
      if (node.verticalContentAlignment === 'Center') block.style.alignContent = 'center';
      for (const child of (node.items || node.columns).filter(show)) block.append(render(child));
    }
    return block;
  }
  host.replaceChildren();
  host.dataset.size = size;
  if (kind === 'classic' && !galleryHeading && size !== 'desktop') {
    host.textContent = 'Desktop Classics are not available on Win+W. Select Desktop to preview this gadget.';
    return;
  }
  if (kind === 'copilot' && !galleryHeading && size !== 'desktop') {
    host.textContent = 'Copilot Sessions is not available on Win+W. Select Desktop to preview this widget.';
    return;
  }
  const head = galleryHeading ?? element('div', undefined, 'widget-head');
  if (!galleryHeading) head.append(element('strong', title));
  if (['classic','copilot'].includes(kind)) head.append(element('small','Desktop only'));
  if (widget.plan || ['map','glucose','status','json','rss','science','system'].includes(kind)) head.append(element('small','Sample data'));
  const body = element('div', undefined, 'card-body');
  for (const item of card.body.filter(show)) body.append(render(item));
  const actions = element('div', undefined, 'actions');
  for (const action of (card.actions || []).filter(show)) {
    if (galleryHeading && action.type === 'Action.OpenUrl') {
      const link = element('a', action.title, 'text-link');
      link.href = action.url === '${mapUrl}'
        ? `https://www.bing.com/maps?cp=${widget.latitude}~${widget.longitude}&lvl=16` : action.url;
      link.append(icon('external'));
      actions.append(link);
      continue;
    }
    const button = element('button', bind(action.title), action.style === 'positive' ? 'primary' : '');
    button.disabled = true;
    if (action.verb) button.dataset.verb = action.verb;
    actions.append(button);
  }
  if (galleryHeading && kind === 'timer') {
    const clock = body.querySelector('[role="timer"]');
    const start = actions.querySelector('[data-verb="start"]');
    const reset = actions.querySelector('[data-verb="reset"]');
    if (clock && start && reset) {
      start.disabled = reset.disabled = false;
      countdown(seconds, clock, start, reset);
    }
  }
  if (actions.childElementCount) body.append(actions);
  if (!galleryHeading) host.append(head);
  host.append(body);
}

if (page === 'home') {
  $('request').defaultValue = agentPrompt.example;
  const desktop = document.querySelector('.desktop-demo');
  for (const handle of desktop.querySelectorAll('.grip')) {
    const tile = handle.closest('.tile');
    let start;
    function move(x, y) {
      const bounds = desktop.getBoundingClientRect();
      const box = tile.getBoundingClientRect();
      const clamp = (v, max) => Math.max(0, Math.min(max, v));
      tile.style.left = `${clamp(x, bounds.width - box.width)}px`;
      tile.style.top = `${clamp(y, bounds.height - box.height)}px`;
      tile.classList.add('moved');
      for (const item of desktop.children) item.classList.toggle('front', item === tile);
    }
    function reset() {
      tile.style.removeProperty('left');
      tile.style.removeProperty('top');
      tile.classList.remove('moved','front');
    }
    handle.title = $('move-help').textContent;
    handle.onpointerdown = e => {
      if (e.button !== 0 || !e.isPrimary) return;
      handle.setPointerCapture(e.pointerId);
      start = {x:e.clientX, y:e.clientY, left:tile.offsetLeft, top:tile.offsetTop};
    };
    handle.onpointermove = e => {
      if (!start || !handle.hasPointerCapture(e.pointerId)) return;
      const x = e.clientX - start.x, y = e.clientY - start.y;
      if (Math.hypot(x, y) > 3 || start.dragging) {
        start.dragging = true;
        move(start.left + x, start.top + y);
      }
    };
    handle.onpointercancel = () => { start = null; };
    handle.onclick = e => {
      if (!e.detail || !start?.dragging) reset();
      start = null;
    };
    handle.onkeydown = e => {
      const delta = { ArrowLeft:[-12,0], ArrowRight:[12,0], ArrowUp:[0,-12], ArrowDown:[0,12] }[e.key];
      if (!delta) return;
      e.preventDefault();
      move(tile.offsetLeft + delta[0], tile.offsetTop + delta[1]);
    };
    new ResizeObserver(reset).observe(desktop);
  }
  const guideStatus = element('div', undefined, 'feedback');
  guideStatus.setAttribute('role','status');
  $('prompt-copy').previousElementSibling.append(guideStatus);
  function copyRequest(full) {
    const request = $('request').value.trim().replace(/\s+/g, ' ');
    if (!request) {
      $('request').focus();
      $('copy-status').textContent = 'Describe a widget first.';
      return;
    }
    const prefix = full ? `${skill}\n${agentPrompt.guidePrefix}` : agentPrompt.prefix;
    copy(`${prefix} ${request}`, full ? guideStatus : $('copy-status'));
  }
  $('request').oninput = () => {
    $('copy-status').textContent = guideStatus.textContent = '';
    $('manual').hidden = true;
  };
  $('prompt-copy').onclick = () => copyRequest(true);
  $('short-copy').onclick = () => copyRequest(false);
}

function gallery(host, keys) {
  for (const key of keys) {
    const item = examples[key];
    const {title, category} = byKey.get(key);
    const topic = item.kind === 'science' && science.find(s => s.topic === item.topic);
    const idea = topic ? { ...topic, id:key, prompt:topic.description,
      note:topic.provider ? `Enable ${topic.provider} in Settings. ${topic.description}` : topic.description }
      : item.kind === 'system' ? { id:key, title, icon:'desktop', prompt:`Show ${title} usage on this PC.`,
        note:'Windows measures this PC locally. The browser shows an illustration.' }
      : item.kind === 'copilot' ? { id:key, title, icon:'desktop', prompt:'Show which GitHub Copilot sessions need me.',
        note:'Lists GitHub Copilot app and CLI sessions on Windows and WSL. Everything is read on this PC.' }
      : recipes.get(key) ?? everyday.find(e => e.id === key) ?? classics.find(e => e.id === key);
    const sample = element('article', undefined, 'sample');
    sample.dataset.kind = key;
    const heading = element(page === 'examples' ? 'h2' : 'h3', title);
    heading.prepend(icon(idea?.icon ?? (key === 'json' ? 'braces' : key)));
    const row = element('div', undefined, 'row');
    row.append(heading);
    const demo = element('div', undefined, 'example-view');
    draw(demo, validate(JSON.stringify(item), galleryArt, ideas, science, windowsTimeZones), 'medium', row);
    const links = element('div', undefined, 'actions gallery-tools');
    const path = `${root}examples/${key}`;
    sample.append(row);
    if (page === 'examples') {
      const bookmark = element('button', undefined, 'bookmark');
      bookmark.type = 'button';
      bookmark.setAttribute('aria-label', `Save ${title} in this browser`);
      bookmark.title = 'Save in this browser';
      bookmark.append(icon('bookmark'));
      row.append(bookmark);
      sample.append(element('p', category, 'category'));
    }
    sample.append(demo);
    if (idea) addRecipeTools(sample, links, idea);
    const actions = [['Edit',`${root}designer/${location.protocol === 'file:' ? 'index.html' : ''}?example=${key}`,'edit'],['Download',`${path}.widgetcanvas`,'download-icon']];
    if (!idea) actions.push(['JSON',`${path}.json`,'braces']);
    for (const [label, href, glyph] of actions) {
      const link = element('a', label, 'text-link');
      link.prepend(icon(glyph));
      link.href = href;
      link.setAttribute('aria-label', `${label} · ${title}`);
      if (label === 'Download') link.download = `${key}.widgetcanvas`;
      links.append(link);
    }
    sample.append(links);
    host.append(sample);
  }
}

function addRecipeTools(sample, links, idea) {
  const { id, title, prompt, feed } = idea;
  const status = element('span', undefined, 'feedback');
  status.setAttribute('role', 'status');
  const manual = element('textarea');
  manual.hidden = manual.readOnly = true;
  manual.setAttribute('aria-label', `Copy manually · ${title}`);
  const request = `${agentPrompt.prefix} ${prompt} Start with https://widgetcanvas.net/examples/${id}.widgetcanvas` +
    (idea.field ? ` (JSON field ${idea.field})` : '') +
    (feed ? ` and show me this public URL to paste into Source, not into the file: ${feed}` : '');
  function copyButton(label, text, message) {
    const button = element('button', label, 'text-link');
    button.type = 'button';
    button.setAttribute('aria-label', `${label} · ${title}`);
    button.addEventListener('click', () => copy(text, status, manual, message));
    return button;
  }
  const ask = copyButton('Copy prompt', request);
  ask.prepend(icon('copy'));
  links.append(ask);
  if (page === 'examples') {
    const info = element('div', undefined, 'feed-info row');
    if (feed) {
      const source = element('a', idea.source);
      source.href = feed;
      info.append(source, copyButton('Copy feed URL', feed, 'Copied. Paste into Source in Widget Canvas.'));
    } else info.append(element('small', idea.note));
    sample.append(info);
  }
  sample.append(status, manual);
}

if (page === 'home') gallery($('gallery'), [
  'copilot-sessions','github-status','aurora-map','glucose','flight-status','earth-now','seattle-traffic',
  ...science.filter(s => s.featured).map(s => `science-${s.topic}`)
]);
if (page === 'examples') {
  const search = $('widget-search');
  const category = $('widget-category');
  const savedOnly = $('saved-only');
  const storageKey = 'widgetCanvasBookmarks';
  const saved = new Set();
  function sessionOnly() {
    $('storage-status').textContent = 'Browser storage unavailable. Bookmarks will last only until you reload.';
  }
  try {
    const keys = JSON.parse(localStorage.getItem(storageKey) ?? '[]');
    if (Array.isArray(keys)) for (const key of keys) if (byKey.has(key)) saved.add(key);
  } catch { sessionOnly(); }
  for (const label of categories) category.add(new Option(label, label));
  const fragment = location.hash.slice(1);
  category.value = categories.find(label => label.toLowerCase().replaceAll(' ', '-') === fragment)
    ?? (fragment === 'starter-title' ? 'Starter templates' : '');
  if (fragment === 'science') search.value = 'science-';
  gallery($('ideas'), byKey.keys());
  const cards = [...$('ideas').children].map(node => {
    const {key, title, category, keywords} = byKey.get(node.dataset.kind);
    const design = examples[key];
    const text = [title, design.id, design.source, design.location?.name, category, key, keywords].join(' ').toLowerCase();
    const button = node.querySelector('.bookmark');
    button.setAttribute('aria-pressed', String(saved.has(key)));
    button.onclick = () => {
      if (saved.has(key)) saved.delete(key);
      else saved.add(key);
      try { localStorage.setItem(storageKey, JSON.stringify([...saved])); } catch { sessionOnly(); }
      button.setAttribute('aria-pressed', String(saved.has(key)));
      filter();
      if (node.hidden) savedOnly.focus();
    };
    return {node, key, category, text};
  });
  let delay;
  function filter() {
    clearTimeout(delay);
    const query = search.value.trim().toLowerCase();
    const onlySaved = savedOnly.getAttribute('aria-pressed') === 'true';
    let count = 0;
    for (const card of cards) {
      card.node.hidden = (onlySaved && !saved.has(card.key)) ||
        (category.value !== '' && category.value !== card.category) || !card.text.includes(query);
      if (!card.node.hidden) count++;
    }
    $('saved-count').textContent = `Saved (${saved.size})`;
    $('result-count').textContent = count ? `${count} ${count === 1 ? 'widget' : 'widgets'}` :
      onlySaved && !saved.size ? 'No bookmarks yet. Select the bookmark on a widget to save it.' :
        'No matching widgets. Try a different search or clear the filters.';
    $('clear-filters').disabled = !search.value && !category.value && !onlySaved;
  }
  search.oninput = () => {
    clearTimeout(delay);
    delay = setTimeout(filter, 200);
  };
  category.onchange = filter;
  savedOnly.onclick = () => {
    savedOnly.setAttribute('aria-pressed', String(savedOnly.getAttribute('aria-pressed') !== 'true'));
    filter();
  };
  $('clear-filters').onclick = () => {
    search.value = category.value = '';
    savedOnly.setAttribute('aria-pressed', 'false');
    if (location.hash) history.replaceState(null, '', location.href.split('#')[0]);
    filter();
    search.focus();
  };
  document.querySelector('.gallery-filters').hidden = false;
  filter();
}

if (page === 'designer') {
  const input = $('json');
  const picker = $('example');
  const pretty = data => JSON.stringify(data, null, 2);
  const locationPanel = $('science-location');
  const defaultLocation = { name:'Redmond, WA', latitude:47.674, longitude:-122.122, timeZone:'America/Los_Angeles' };
  for (const zone of windowsTimeZones) $('place-zones').append(new Option(zone,zone));
  function showLocation(widget) {
    locationPanel.hidden = widget.kind !== 'science';
    if (locationPanel.hidden) return;
    const topic = science.find(s => s.topic === widget.topic);
    const loc = widget.location ?? topic.location ?? defaultLocation;
    locationPanel.querySelector('summary').textContent = `Observing location: ${loc.name}`;
    $('place-name').value = loc.name;
    $('place-lat').value = loc.latitude;
    $('place-lon').value = loc.longitude;
    $('place-zone').value = loc.timeZone;
    $('station-label').hidden = widget.topic !== 'tides';
    $('place-station').value = loc.station ?? '';
    $('provider-note').textContent = topic.disclosure ?? 'Calculated locally. No location is sent.';
    $('location-status').textContent = '';
  }
  $('set-location').onclick = () => {
    try {
      const widget = JSON.parse(input.value);
      const place = { name:$('place-name').value.trim(), latitude:$('place-lat').valueAsNumber,
        longitude:$('place-lon').valueAsNumber, timeZone:$('place-zone').value.trim() };
      const station = $('place-station').value.trim();
      if (widget.topic === 'tides' && station) place.station = station;
      const next = pretty({ ...widget, location:place });
      validate(next, galleryArt, ideas, science, windowsTimeZones);
      input.value = next;
      refresh();
      $('location-status').textContent = `Saved in the widget JSON: ${place.name}`;
    } catch (e) { $('location-status').textContent = e.message; }
  };
  let timeout;
  function error(message) {
    locationPanel.hidden = true;
    $('validation').textContent = message;
    input.setAttribute('aria-invalid','true');
    $('download').disabled = $('copy-json').disabled = $('format').disabled = true;
    $('preview').textContent = 'Fix the JSON to resume previewing.';
  }
  function refresh(syncLocation = true) {
    clearTimeout(timeout);
    try {
      const widget = validate(input.value, galleryArt, ideas, science, windowsTimeZones);
      if (syncLocation) showLocation(widget);
      draw($('preview'), widget, document.querySelector('input[name=size]:checked').value);
      input.setAttribute('aria-invalid','false');
      $('validation').textContent = widget.publicFeed ? '✓ Passed browser checks · Includes a public feed URL' : '✓ Passed browser checks';
      if (widget.kind === 'science') $('validation').textContent += ' · Sample only. Location applies in Windows.';
      if (widget.plan) $('validation').textContent += ' · Illustration only. Plan changes apply in Windows.';
      if (widget.kind === 'system') $('validation').textContent += ' · Sample only. Windows measures usage locally.';
      if (widget.kind === 'copilot') $('validation').textContent += ' · Sample image. Windows shows your own sessions.';
      if (widget.kind === 'classic') $('validation').textContent += ' · Sample image. Try the controls in Desktop Classics on Windows.';
      $('download').disabled = $('copy-json').disabled = $('format').disabled = false;
      return widget;
    } catch (e) { error(e.message); }
  }
  function load() {
    input.value = pretty(examples[picker.value]);
    $('copy-status').textContent = '';
    refresh();
  }
  for (const label of categories) {
    const group = element('optgroup');
    group.label = label;
    for (const {key,title,category} of catalog) if (category === label) group.append(new Option(title,key));
    picker.append(group);
  }
  const initial = new URLSearchParams(location.search).get('example');
  picker.value = Object.hasOwn(examples, initial) ? initial : 'timer';
  picker.onchange = load;
  input.oninput = () => {
    clearTimeout(timeout);
    $('validation').textContent = $('copy-status').textContent = '';
    input.setAttribute('aria-invalid','false');
    timeout = setTimeout(refresh, 400);
  };
  input.onblur = refresh;
  document.querySelector('.modes').onchange = () => refresh(false);
  $('format').onclick = () => { if (refresh()) { input.value = pretty(JSON.parse(input.value)); refresh(); } };
  $('copy-json').onclick = () => { if (refresh()) copy(input.value, $('copy-status'), input, 'JSON copied.'); };
  $('open-file').onclick = () => $('file').click();
  for (const url of Object.keys(galleryArt)) $('art-picker').add(new Option(url.split('/').pop(), url));
  $('copy-art').onclick = () => copy($('art-picker').value, $('art-status'), $('art-manual'), 'Image URL copied.');
  $('local-art').onchange = async event => {
    const file = event.target.files[0];
    if (!file) return;
    event.target.value = '';
    const original = input.value;
    try {
      if (file.size > 45000) throw new Error('Choose a PNG up to 45,000 bytes.');
      const bytes = new Uint8Array(await file.arrayBuffer());
      const url = 'data:image/png;base64,' + btoa(String.fromCharCode(...bytes));
      const image = new Image();
      image.src = url;
      await image.decode();
      if (original !== input.value) throw new Error('The widget changed. Choose your PNG again.');
      const widget = JSON.parse(original);
      if (widget.kind === 'map') widget.sampleImage = url;
      else {
        const card = widget.card ?? widget;
        card.body.unshift({type:'Image', url, altText:'Custom image', size:'Stretch', $when:'${showDetails}'});
      }
      const next = pretty(widget);
      validate(next, galleryArt, ideas, science, windowsTimeZones);
      input.value = next;
      refresh();
      $('art-status').textContent = 'PNG embedded locally. Review its description before sharing.';
    } catch (e) { $('art-status').textContent = `Could not add PNG: ${e.message}`; }
  };
  $('file').onchange = async event => {
    const file = event.target.files[0];
    if (!file) return;
    try {
      if (file.size > 262144) throw new Error('File too large.');
      input.value = await file.text();
      refresh();
    } catch (e) { error(e.message); }
    event.target.value = '';
  };
  $('download').onclick = () => {
    const widget = refresh();
    if (!widget) return;
    const a = element('a');
    a.href = URL.createObjectURL(new Blob([input.value], {type:'application/octet-stream'}));
    a.download = `${widget.id}.widgetcanvas`;
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
  };
  load();
}
