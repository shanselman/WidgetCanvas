import { readFileSync, writeFileSync, mkdirSync, copyFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';
import { validate } from '../site/profile.mjs';

const repo = fileURLToPath(new URL('../', import.meta.url));
const out = join(repo, 'artifacts', 'pages');
const releases = 'https://github.com/shanselman/WidgetCanvas/releases';
const tag = process.env.WIDGET_RELEASE;
if (tag && !/^v\d+\.\d+\.\d+$/.test(tag)) throw new Error('Expected a stable release tag');
const bundle = tag ? `${releases}/download/${tag}/WidgetCanvas-${tag}.msixbundle` : `${releases}/latest`;
const read = path => readFileSync(join(repo, path), 'utf8');
const write = (path, text) => writeFileSync(join(out, path), text);
for (const dir of ['', 'examples', 'designer', 'arrange-windows-widgets']) {
  mkdirSync(join(out, dir), { recursive: true });
}
for (const file of ['SKILL.md', 'llms.txt', 'INSTALL.txt']) copyFileSync(join(repo, 'site', file), join(out, file));
copyFileSync(join(repo, 'schema/widget.schema.json'), join(out, 'schema.json'));
copyFileSync(join(repo, '.github/skills/arrange-windows-widgets/SKILL.md'), join(out, 'arrange-windows-widgets/SKILL.md'));
const examples = {};
for (const key of ['timer', 'departure', 'status', 'glucose', 'map', 'json', 'note']) {
  const raw = read(key === 'departure' ? 'examples/cards/departure.json' : `examples/${key}.json`);
  validate(raw);
  examples[key] = JSON.parse(raw);
  write(`examples/${key}.json`, raw);
  write(`examples/${key}.widgetcanvas`, raw);
}
const ideas = JSON.parse(read('site/ideas.json'));
const artwork = name => `data:image/png;base64,${readFileSync(join(repo, 'site', 'art', `${name}.png`)).toString('base64')}`;
const charts = {};
for (const { feed, prompt, icon, link, art, alt, display, note, credit, ...widget } of ideas) {
  const url = feed && new URL(feed);
  if ((url ? url.protocol !== 'https:' || url.username || url.password || url.hash : !note) ||
      !prompt || !icon || Object.hasOwn(examples, widget.id))
    throw new Error(`Invalid or duplicate idea: ${widget.id}`);
  const { kind, chart } = widget;
  const card = structuredClone(examples[kind === 'rss' ? 'json' : kind].card);
  if (kind === 'map') {
    widget.sampleImage = artwork(art);
  } else {
    const value = card.body.find(item => item.id === 'value');
    if (display) value.text = display;
    if (widget.healthyValue || kind === 'rss') value.size = 'Large';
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
  examples[widget.id] = validate(raw);
  write(`examples/${widget.id}.json`, raw);
  write(`examples/${widget.id}.widgetcanvas`, raw);
}
const safeJSON = data => JSON.stringify(data).replaceAll('<', '\\u003c');
const map = readFileSync(join(repo, 'src/WidgetHost/Assets/Map.png')).toString('base64');
const icon = readFileSync(join(repo, 'src/WidgetHost/Assets/Square44x44Logo.scale-200.png')).toString('base64');
const layout = read('site/layout.html');
const script = `const examples = ${safeJSON(examples)};
const ideas = ${safeJSON(ideas)};
const charts = ${safeJSON(charts)};
const skill = ${safeJSON(read('site/SKILL.md'))};
const sampleMap = "data:image/png;base64,${map}";
${read('site/profile.mjs')}
${read('site/ui.js')}`;
for (const [page, title] of Object.entries({
  home: 'Widget Canvas · Desktop widgets for Windows 11',
  examples: 'Widget gallery · Widget Canvas',
  designer: 'Widget designer · Widget Canvas'
})) {
  const path = page === 'home' ? '' : `${page}/`;
  const html = layout.replace('{{title}}', title)
    .replace('{{page}}', page)
    .replace('{{style}}', () => read('site/style.css'))
    .replace('{{content}}', () => read(`site/${page}.html`))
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
