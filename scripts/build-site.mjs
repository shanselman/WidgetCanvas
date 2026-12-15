import { readFileSync, writeFileSync, mkdirSync, copyFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';
import { validate } from '../site/profile.mjs';

const repo = fileURLToPath(new URL('../', import.meta.url));
const out = join(repo, 'artifacts', 'pages');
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
const safeJSON = data => JSON.stringify(data).replaceAll('<', '\\u003c');
const map = readFileSync(join(repo, 'src/WidgetHost/Assets/Map.png')).toString('base64');
const icon = readFileSync(join(repo, 'src/WidgetHost/Assets/Square44x44Logo.scale-200.png')).toString('base64');
const layout = read('site/layout.html');
const script = `const examples = ${safeJSON(examples)};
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
    .replaceAll('{{icon}}', `data:image/png;base64,${icon}`)
    .replace('{{icons}}', () => read('site/icons.svg'))
    .replace('{{landscape}}', () => read('site/landscape.svg'))
    .replaceAll('{{root}}', path ? '../' : './')
    .replace('{{code}}', () => script);
  write(`${path}index.html`, html);
}
console.log(`Built Widget Canvas Pages in ${out}`);
