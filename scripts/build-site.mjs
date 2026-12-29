import { readFileSync, writeFileSync, mkdirSync, copyFileSync, readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';
import { execFileSync } from 'node:child_process';
import { validate } from '../site/profile.mjs';

if (Number(process.versions.node.split('.')[0]) < 22) throw new Error('Widget Canvas requires Node.js 22+ to build the gallery.');

const repo = fileURLToPath(new URL('../', import.meta.url));
const out = join(repo, 'artifacts', 'pages');
const releases = 'https://github.com/shanselman/WidgetCanvas/releases';
const tag = process.env.WIDGET_RELEASE;
if (tag && !/^v\d+\.\d+\.\d+$/.test(tag)) throw new Error('Expected a stable release tag');
const bundle = tag ? `${releases}/download/${tag}/WidgetCanvas-${tag}.msixbundle` : `${releases}/latest`;
const read = path => readFileSync(join(repo, path), 'utf8');
const windows = process.argv[2] === '--windows-catalog';
const starters = {timer:'Tea timer', departure:'Train itinerary', status:'Website status',
  glucose:'Glucose trend', map:'Map snapshot', json:'JSON metric', note:'Reminder'};
const examples = {};
const downloads = new Map();
for (const key of Object.keys(starters)) {
  const raw = read(key === 'departure' ? 'examples/cards/departure.json' : `examples/${key}.json`);
  validate(raw);
  examples[key] = JSON.parse(raw);
  downloads.set(key, raw);
}
const ideas = JSON.parse(read('site/ideas.json'));
const agentPrompt = JSON.parse(read('site/prompt.json'));
for (const key of ['prefix', 'example', 'guidePrefix']) {
  if (!agentPrompt[key]?.trim() || agentPrompt[key] !== agentPrompt[key].trim().replace(/\s+/g, ' '))
    throw new Error(`Expected a non-empty single line for prompt.${key}`);
}
const firstIdea = ideas.find(idea => idea.id === agentPrompt.exampleId);
if (!firstIdea || !read('README.md').includes(`${agentPrompt.prefix} ${agentPrompt.example}`))
  throw new Error('Keep the shared example, gallery and README prompt in sync.');
firstIdea.prompt = agentPrompt.example;
const artRoot = 'https://widgetcanvas.net/art/';
const galleryArt = {};
const imageSizes = {};
for (const file of readdirSync(join(repo, 'site', 'art')).filter(file => file.endsWith('.png'))) {
  const png = readFileSync(join(repo, 'site', 'art', file));
  if (!/^[a-z0-9-]+\.png$/.test(file) || png.length > 45000 || png.readBigUInt64BE() !== 0x89504e470d0a1a0an)
    throw new Error(`Invalid gallery image: ${file}`);
  galleryArt[artRoot + file] = `art/${file}`;
  imageSizes[`art/${file}`] = [png.readUInt32BE(16), png.readUInt32BE(20)];
}
function artwork(name) {
  const url = `${artRoot}${name}.png`;
  if (!Object.hasOwn(galleryArt, url)) throw new Error(`Missing artwork: ${name}`);
  return url;
}
const charts = {};
for (const { feed, portable, prompt, icon, link, art, alt, display, note, credit, route, sample, ...widget } of ideas) {
  const url = feed && new URL(feed);
  if ((url ? url.protocol !== 'https:' || url.username || url.password || url.hash : !note) ||
      !prompt || !icon || Object.hasOwn(examples, widget.id))
    throw new Error(`Invalid or duplicate idea: ${widget.id}`);
  const { kind, chart } = widget;
  const card = structuredClone(examples[kind === 'rss' ? 'json' : kind].card);
  if (kind === 'map') {
    widget.sampleImage ??= artwork(art);
    if (widget.imageView) {
      Object.assign(card.body[0], {height:'220px', horizontalAlignment:'Center'});
      card.actions.unshift(...examples.status.card.actions);
    }
  } else {
    const value = card.body.find(item => item.id === 'value');
    if (display) value.text = display;
    if (route) {
      const airport = ({code, city}, horizontalAlignment) => ({ type: 'Column', width: 'stretch', items: [
        {type: 'TextBlock', text: code, horizontalAlignment, size: 'ExtraLarge', weight: 'Bolder'},
        {type: 'TextBlock', text: city, horizontalAlignment, size: 'Small', isSubtle: true, spacing: 'Small'}
      ] });
      card.body.unshift({type:'ColumnSet', $when:'${showDetails}', columns:[
        airport(route[0], 'Left'),
        {type:'Column', width:'auto', verticalContentAlignment:'Center', items:[
          {type:'TextBlock', text:'→', size:'Large', color:'Accent'}
        ]},
        airport(route[1], 'Right')
      ]});
      value.size = 'Medium';
      value.separator = true;
    }
    if (widget.healthyValue || kind === 'rss' || sample) value.size = 'Large';
    if (art) {
      const image = { type: 'Image', url: artwork(art), altText: alt, size: 'Stretch', $when: '${showDetails}' };
      if (chart === 'battery') {
        card.body[0] = { type: 'ColumnSet', columns: [
          { type: 'Column', width: 2, verticalContentAlignment: 'Center', items: [value] },
          { type: 'Column', width: 3, $when: '${showDetails}', items: [image] }
        ] };
      } else card.body.unshift(image);
    }
    if (kind === 'timer') {
      const countdown = card.body[0];
      card.body = [{ type: 'ColumnSet', columns: [
        { type: 'Column', width: 'auto', verticalContentAlignment: 'Center', items: [
          { type: 'TextBlock', text: '${caption}', size: 'Small', isSubtle: true, $when: '${showDetails}' }, countdown
        ] },
        { type: 'Column', width: 'stretch', separator: true, $when: '${showDetails}', items: [
          { type: 'TextBlock', text: 'Before you go', weight: 'Bolder', wrap: true },
          { type: 'TextBlock', text: 'Tickets, keys and parking pass', wrap: true, size: 'Small', spacing: 'Small' }
        ] }
      ] }];
    }
    if (kind === 'status')
      card.body.splice(1, 0, { type: 'TextBlock', text: '${caption}', wrap: true, $when: '${showDetails}' });
    if (chart) {
      charts[chart] ??= artwork(chart);
      card.body.splice(card.body.findIndex(item => item.text === '${caption}'), 0,
        { type: 'Image', url: '${image}', size: 'Stretch', altText: '${caption}', $when: '${showImage}' });
    }
    if (kind === 'json' && art && !chart) {
      const [banner, metric, caption, time] = card.body;
      card.body = [banner, { type: 'ColumnSet', columns: [
        { type: 'Column', width: 'auto', verticalContentAlignment: 'Center', items: [metric] },
        { type: 'Column', width: 'stretch', verticalContentAlignment: 'Center', items: [caption, time] }
      ] }];
    }
    if (credit) card.body.push({ type: 'TextBlock', text: credit, size: 'Small', isSubtle: true, wrap: true, $when: '${showDetails}' });
  }
  if (link) card.actions.push({ type: 'Action.OpenUrl', ...link });
  const raw = JSON.stringify({ version: 2, ...widget, card }, null, 2);
  examples[widget.id] = validate(raw, galleryArt);
  if (portable) {
    if (!feed || url.href !== feed) throw new Error(`Expected a canonical public feed for ${widget.id}`);
    validate(JSON.stringify({ ...examples[widget.id], publicFeed: feed }), galleryArt, ideas);
  }
  downloads.set(widget.id, raw);
}
const science = JSON.parse(read('site/science.json'));
const samples = JSON.parse(read('site/science/samples.json'));
const scienceTemplate = JSON.parse(read('examples/science.json'));
const topics = JSON.parse(read('schema/widget.schema.json')).properties.topic.enum;
if (new Set(science.map(s => s.topic)).size !== topics.length || topics.some(t => !science.some(s => s.topic === t)))
  throw new Error('Keep science topics and schema in sync.');
for (const topic of science) {
  const id = `science-${topic.topic}`;
  if (examples[id] || !samples[topic.topic]?.value || !samples[topic.topic]?.detail)
    throw new Error(`Missing or duplicate science preview: ${id}`);
  const widget = { ...scienceTemplate, id, title:topic.title, topic:topic.topic };
  const raw = JSON.stringify(widget, null, 2);
  examples[id] = validate(raw, galleryArt, ideas, science);
  downloads.set(id, raw);
}
const everydayTemplate = JSON.parse(read('examples/everyday.json'));
const everyday = JSON.parse(read('site/everyday.json')).map(({icon, note, ...overrides}) => {
  const widget = { ...structuredClone(everydayTemplate), ...overrides };
  const type = widget.plan.type;
  const id = widget.id = `daily-${type}`;
  if (examples[id] || !icon || !note) throw new Error(`Invalid or duplicate everyday widget: ${id}`);
  if (type === 'mouse' || widget.kind === 'json')
    widget.card.actions = [{type:'Action.Execute', verb:'refresh', title:type === 'mouse' ? 'Locate in 2 seconds' : 'Refresh', $when:'${canRefresh}'}];
  const raw = JSON.stringify(widget, null, 2);
  examples[id] = validate(raw);
  downloads.set(id, raw);
  return {id, icon, note, title:widget.title, prompt:note};
});
const cpu = JSON.parse(read('examples/system.json'));
const meters = [cpu, {...cpu, id:'cpu-gpu-ram', title:'CPU + GPU + RAM', chart:'cpu-gpu-ram'}];
for (const meter of meters) {
  const raw = JSON.stringify(meter, null, 2);
  examples[meter.id] = validate(raw);
  downloads.set(meter.id, raw);
  charts[meter.chart] = artwork(meter.chart);
}
const copilot = JSON.parse(read('examples/copilot.json'));
downloads.set(copilot.id, JSON.stringify(copilot, null, 2));
examples[copilot.id] = validate(downloads.get(copilot.id), galleryArt);
const classicTemplate = JSON.parse(read('examples/classic.json'));
const classics = JSON.parse(read('site/classics.json')).map(({key, title, icon, alt, note}) => {
  const id = `classic-${key}`;
  if (examples[id] || !icon || !note || !alt) throw new Error(`Invalid or duplicate classic: ${id}`);
  const widget = { ...structuredClone(classicTemplate), id, title };
  Object.assign(widget.card.body[0], {url:artwork(id), altText:alt});
  const raw = JSON.stringify(widget, null, 2);
  examples[id] = validate(raw, galleryArt);
  downloads.set(id, raw);
  return {id, title, icon, note, prompt:`Show the ${title} gadget from Desktop Classics. ${note}`};
});
for (const path of Object.values(galleryArt))
  if (path.startsWith('art/classic-') && !classics.some(c => path === `art/${c.id}.png`))
    throw new Error(`Unregistered Desktop Classic: ${path}`);
const exampleGroups = {
  'Starter templates': Object.keys(starters),
  'Desktop Classics': classics.map(item => item.id),
  'Everyday': everyday.map(item => item.id),
  'Gallery': ideas.filter(item => item.kind !== 'map').map(item => item.id),
  'Maps and cameras': ideas.filter(item => item.kind === 'map').map(item => item.id),
  'This PC': [copilot.id, ...meters.map(item => item.id)]
};
for (const [group, label] of [['Sky','Astronomy'], ['Earth','Earth sciences'], ['Almanac','Almanac']])
  exampleGroups[label] = science.filter(s => s.group === group).map(s => `science-${s.topic}`);
// One ordered catalog drives both galleries and the designer. Downloads remain disconnected.
const catalog = Object.entries(exampleGroups).flatMap(([category, keys]) => keys.map(key => {
  const widget = examples[key];
  const title = starters[key] ?? widget.title;
  const idea = ideas.find(i => i.id === key) ?? everyday.find(i => i.id === key) ?? classics.find(i => i.id === key);
  const topic = science.find(s => s.topic === widget.topic);
  const sample = samples[widget.topic];
  const keywords = [widget.title, widget.source, widget.caption, idea?.prompt, topic?.description, topic?.provider,
    widget.kind === 'system' && 'System performance processor memory usage', key === 'cpu-gpu-ram' && 'graphics',
    widget.kind === 'copilot' && 'GitHub Copilot app CLI terminal WSL agents sessions waiting input approval working status',
    widget.kind === 'classic' && `${key === 'classic-modern-player' ? 'Fluent' : 'Windows 7 gadgets'} ${widget.card.body[0].altText}`];
  // Give standalone cards a stable gallery ID. Only Windows offers opt-in connection on import.
  const design = widget.type === 'AdaptiveCard' ? {version:2, id:key, title, kind:'note', card:widget}
    : idea?.portable ? {...widget, publicFeed:idea.feed} : widget;
  return {key, title, category, keywords:keywords.filter(Boolean).join(' '), design,
    value:sample?.value ?? idea?.sample, detail:sample?.detail, credit:sample?.source ?? topic?.provider};
}));
if (new Set(catalog.map(item => item.key)).size !== catalog.length || catalog.length !== downloads.size)
  throw new Error('Every example needs exactly one category.');
const first = [...science.filter(s => s.featured).map(s => `science-${s.topic}`),
  agentPrompt.exampleId, 'hello-insat', ...exampleGroups['This PC'], 'aurora-map', 'seattle-traffic', 'rivian-charge',
  ...exampleGroups['Desktop Classics'], ...exampleGroups.Everyday];
const priority = new Map(first.map((key, i) => [key, i]));
const hasImage = node => node.type === 'Image' || (node.body ?? node.items ?? node.columns ?? []).some(hasImage);
const rank = item => priority.get(item.key) ?? (item.design.kind === 'science' ? first.length :
  hasImage(item.design.card) ? first.length + 1 : first.length + 2);
catalog.sort((a, b) => rank(a) - rank(b));
if (windows) {
  writeFileSync(process.argv[3], JSON.stringify(catalog));
  process.exit(0);
}

const write = (path, text) => writeFileSync(join(out, path), text);
const dailySamples = JSON.parse(read('site/everyday/samples.json'));
mkdirSync(join(out, 'everyday'), { recursive: true });
write('everyday/guide.txt', read('docs/everyday.md'));
for (const {id} of everyday) {
  const type = examples[id].plan.type;
  if (!dailySamples[type]?.value || !dailySamples[type]?.detail) throw new Error(`Missing everyday sample: ${type}`);
  copyFileSync(join(repo, 'site', 'everyday', `${type}.png`), join(out, 'everyday', `${type}.png`));
}
for (const dir of ['', 'examples', 'designer', 'science', 'arrange-windows-widgets', 'art'])
  mkdirSync(join(out, dir), { recursive: true });
for (const file of ['SKILL.md', 'llms.txt', 'INSTALL.txt', 'widget-canvas-preview.png']) copyFileSync(join(repo, 'site', file), join(out, file));
copyFileSync(join(repo, 'schema/widget.schema.json'), join(out, 'schema.json'));
copyFileSync(join(repo, 'THIRD-PARTY-NOTICES.txt'), join(out, 'THIRD-PARTY-NOTICES.txt'));
copyFileSync(join(repo, '.github/skills/arrange-windows-widgets/SKILL.md'), join(out, 'arrange-windows-widgets/SKILL.md'));
for (const path of Object.values(galleryArt)) copyFileSync(join(repo, 'site', path), join(out, path));
write('art/index.json', JSON.stringify(Object.keys(galleryArt), null, 2));
for (const {topic} of science)
  copyFileSync(join(repo, 'site', 'science', `${topic}.png`), join(out, 'science', `${topic}.png`));
for (const [key, raw] of downloads) {
  write(`examples/${key}.json`, raw);
  write(`examples/${key}.widgetcanvas`, raw);
}
const safeJSON = data => JSON.stringify(data).replaceAll('<', '\\u003c');
const map = readFileSync(join(repo, 'src/WidgetHost/Assets/Map.png')).toString('base64');
const icon = readFileSync(join(repo, 'src/WidgetHost/Assets/Square44x44Logo.scale-200.png')).toString('base64');
const layout = read('site/layout.html');
// The browser accepts some IANA zones that Windows cannot resolve. Check the
// same two APIs as ScienceLocation.Validate when building the offline designer.
const candidates = [...new Set([...Intl.supportedValuesOf('timeZone'), 'UTC', 'Etc/UTC', 'Asia/Kolkata', 'Europe/Kyiv'])].sort();
const timeZones = JSON.parse(execFileSync('pwsh', ['-NoProfile', '-NonInteractive', '-Command', `
  $ErrorActionPreference = 'Stop'
  $zones = [Console]::In.ReadToEnd() | ConvertFrom-Json
  $id = $zone = $null
  $zones | Where-Object {
    [TimeZoneInfo]::TryConvertIanaIdToWindowsId($_, [ref]$id) -and
    [TimeZoneInfo]::TryFindSystemTimeZoneById($_, [ref]$zone)
  } | ConvertTo-Json -AsArray -Compress
`], { input: JSON.stringify(candidates), encoding: 'utf8' }));
for (const zone of ['America/Los_Angeles', ...science.map(s => s.location?.timeZone).filter(Boolean)])
  if (!timeZones.includes(zone)) throw new Error(`Missing gallery time zone: ${zone}`);
const script = `const examples = ${safeJSON(examples)};
const windowsTimeZones = new Set(${safeJSON(timeZones)});
const galleryArt = ${safeJSON(galleryArt)};
const imageSizes = ${safeJSON(imageSizes)};
const agentPrompt = ${safeJSON(agentPrompt)};
const ideas = ${safeJSON(ideas)};
const catalog = ${safeJSON(catalog.map(({key,title,category,keywords}) => ({key,title,category,keywords})))};
const everyday = ${safeJSON(everyday)};
const classics = ${safeJSON(classics)};
const dailySamples = ${safeJSON(dailySamples)};
const science = ${safeJSON(science)};
const scienceSamples = ${safeJSON(samples)};
const charts = ${safeJSON(charts)};
const skill = ${safeJSON(read('site/SKILL.md').trimEnd().replaceAll('\r\n', '\n'))};
const sampleMap = "data:image/png;base64,${map}";
${read('site/profile.mjs')}
${read('site/ui.js')}`;
for (const [page, [title, description]] of Object.entries({
  home: ['Widget Canvas for Windows 11', 'Make your own widgets with one prompt. Float them on your desktop or pin them to Win+W.'],
  examples: ['Widget gallery · Widget Canvas', `Search ${catalog.length} Windows widgets, preview sample data and download an editable design.`],
  designer: ['Widget designer · Widget Canvas', 'Edit an Adaptive Card, preview each Windows widget size and download the result.']
})) {
  const path = page === 'home' ? '' : `${page}/`;
  const html = layout.replaceAll('{{title}}', title)
    .replaceAll('{{description}}', description)
    .replaceAll('{{canonical}}', `https://widgetcanvas.net/${path}`)
    .replace('{{page}}', page)
    .replace('{{style}}', () => read('site/style.css'))
    .replace('{{content}}', () => read(`site/${page}.html`))
    .replaceAll('{{widgetCount}}', catalog.length)
    .replace('{{bundle}}', bundle)
    .replace('{{checksum}}', tag ? `${bundle}.sha256` : bundle)
    .replaceAll('{{icon}}', `data:image/png;base64,${icon}`)
    .replace('{{icons}}', () => read('site/icons.svg'))
    .replace('{{landscape}}', () => read('site/landscape.svg'))
    .replaceAll('{{root}}', path ? '../' : './')
    .replace('{{code}}', () => script);
  write(`${path}index.html`, html);
}
console.log(`Built Widget Canvas Pages in ${out}`);
