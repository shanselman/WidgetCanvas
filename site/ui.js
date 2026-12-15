const $ = id => document.getElementById(id);
const page = document.body.dataset.page;
const root = document.body.dataset.root;
document.querySelector(`[data-nav="${page}"]`)?.setAttribute('aria-current', 'page');
const names = {timer:'Tea timer', departure:'Train itinerary', glucose:'Glucose trend', map:'Map snapshot',
  status:'Website status', json:'JSON metric', note:'Reminder'};
const element = (tag, text, cls) => {
  const el = document.createElement(tag);
  if (text !== undefined) el.textContent = text;
  if (cls) el.className = cls;
  return el;
};
const duration = seconds => [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60]
  .slice(seconds >= 3600 ? 0 : 1).map(n => String(n).padStart(2, '0')).join(':');

async function copy(text) {
  const status = $('copy-status');
  const manual = $('manual') || $('json');
  try {
    await navigator.clipboard.writeText(text);
    if ($('manual')) manual.hidden = true;
    status.textContent = page === 'home' ? 'Prompt copied. Paste it into your AI chat.' : 'JSON copied.';
  } catch {
    manual.hidden = false;
    manual.value = text;
    manual.select();
    status.textContent = 'Clipboard unavailable. Copy the selected text manually.';
  }
}

function draw(host, widget, size = 'desktop') {
  const { kind, card, title, caption, seconds, hours = 6 } = widget;
  const details = size !== 'small';
  const flags = { showDetails: details, showImage: details && ['map','glucose'].includes(kind), canStart:true, running:false, canRefresh:false };
  const values = { title, caption, remaining:duration(seconds || 0), startLabel:'Start', range:`Last ${hours} hours`,
    time: kind === 'glucose' ? 'Reading at 3:53 PM' : 'Checked at 3:53 PM', trend:'→ Flat',
    value: kind === 'glucose' ? '108 mg/dL' : kind === 'status' ? 'HTTP 200' : '42' };
  const bind = s => s.replace(/\$\{(\w+)\}/g, (_, k) => values[k]);
  const show = node => node.isVisible !== false && (!node.$when || flags[node.$when.slice(2,-1)]);
  function render(node) {
    const block = element('div');
    if (node.separator) block.classList.add('divided');
    if (node.type === 'TextBlock') {
      block.textContent = bind(node.text);
      const scale = { small:'.8125rem', medium:'1.125rem', large:'1.3rem', extralarge:size === 'small' ? '1.2rem' : size === 'medium' ? '1.5rem' : '2rem' };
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
        line.setAttribute('stroke','var(--cp-accent)');
        line.setAttribute('stroke-width','2.5');
        svg.append(line);
        block.append(svg);
      } else {
        const img = element('img');
        img.src = node.url === '${image}' ? sampleMap : node.url;
        img.alt = alt;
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
      for (const child of (node.items || node.columns).filter(show)) block.append(render(child));
    }
    return block;
  }
  host.replaceChildren();
  host.dataset.size = size;
  const head = element('div', undefined, 'widget-head');
  if (page !== 'examples') head.append(element('strong', title));
  if (['map','glucose','status','json'].includes(kind)) head.append(element('small','Sample data'));
  const body = element('div', undefined, 'card-body');
  for (const item of card.body.filter(show)) body.append(render(item));
  const actions = element('div', undefined, 'actions');
  for (const action of (card.actions || []).filter(show)) {
    const button = element('button', bind(action.title), action.style === 'positive' ? 'primary' : '');
    button.disabled = true;
    actions.append(button);
  }
  if (actions.childElementCount) body.append(actions);
  if (head.childElementCount) host.append(head);
  host.append(body);
}

if (page === 'home') {
  let left = 1500, end = 0, timer;
  function tick() {
    if (end) left = Math.max(0, Math.ceil((end - Date.now()) / 1000));
    if (!left) { end = 0; clearInterval(timer); }
    $('clock').textContent = duration(left);
    $('toggle').textContent = end ? 'Pause' : left && left < 1500 ? 'Resume' : 'Start';
    $('arc').setAttribute('stroke-dashoffset', 100 * (1 - left / 1500));
  }
  $('toggle').onclick = () => {
    clearInterval(timer);
    if (end) end = 0;
    else { end = Date.now() + (left || 1500) * 1000; timer = setInterval(tick, 250); }
    tick();
  };
  $('reset').onclick = () => { clearInterval(timer); end = 0; left = 1500; tick(); };
  $('prompt-copy').onclick = () => copy(`${skill}\nMy actual request (use this instead of the example):\n${$('request').value.trim()}`);
  $('short-copy').onclick = () => copy(`Read https://shanselman.github.io/WidgetCanvas/SKILL.md and return only the Widget Canvas JSON for this request: ${$('request').value.trim()}`);
}

if (page === 'examples') {
  for (const [key, item] of Object.entries(examples)) {
    const sample = element('article', undefined, 'sample');
    const row = element('div', undefined, 'row');
    row.append(element('h2', names[key]), element('small', key === 'departure' ? 'Adaptive Card' : item.kind));
    const demo = element('div');
    draw(demo, validate(JSON.stringify(item)), 'medium');
    const links = element('div', undefined, 'actions');
    for (const [label, href] of [['Edit',`${root}designer/?example=${key}`],['Download',`${key}.widgetcanvas`],['JSON',`${key}.json`]]) {
      const link = element('a', label, label === 'Edit' ? 'button primary' : 'button');
      link.href = href;
      link.setAttribute('aria-label', `${label} · ${names[key]}`);
      if (label === 'Download') link.download = href;
      links.append(link);
    }
    sample.append(row, demo, links);
    $('gallery').append(sample);
  }
}

if (page === 'designer') {
  const input = $('json');
  const picker = $('example');
  const pretty = data => JSON.stringify(data, null, 2);
  let timeout;
  function error(message) {
    $('validation').textContent = message;
    input.setAttribute('aria-invalid','true');
    $('download').disabled = $('copy-json').disabled = $('format').disabled = true;
    $('preview').textContent = 'Fix the JSON to resume previewing.';
  }
  function refresh() {
    clearTimeout(timeout);
    try {
      const widget = validate(input.value);
      draw($('preview'), widget, document.querySelector('input[name=size]:checked').value);
      input.setAttribute('aria-invalid','false');
      $('validation').textContent = '✓ Passed browser checks';
      $('download').disabled = $('copy-json').disabled = $('format').disabled = false;
      return widget;
    } catch (e) { error(e.message); }
  }
  function load() {
    input.value = pretty(examples[picker.value]);
    $('copy-status').textContent = '';
    refresh();
  }
  for (const key of Object.keys(examples)) picker.add(new Option(names[key],key));
  const initial = new URLSearchParams(location.search).get('example');
  if (Object.hasOwn(examples, initial)) picker.value = initial;
  picker.onchange = load;
  input.oninput = () => {
    clearTimeout(timeout);
    $('validation').textContent = $('copy-status').textContent = '';
    input.setAttribute('aria-invalid','false');
    timeout = setTimeout(refresh, 400);
  };
  input.onblur = refresh;
  document.querySelector('.modes').onchange = refresh;
  $('format').onclick = () => { if (refresh()) { input.value = pretty(JSON.parse(input.value)); refresh(); } };
  $('copy-json').onclick = () => { if (refresh()) copy(input.value); };
  $('open-file').onclick = () => $('file').click();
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
