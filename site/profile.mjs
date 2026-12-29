// Offline authoring checks. WidgetCore remains authoritative when importing.
export function validate(source, galleryArt = {}, feedCatalog = [], scienceCatalog = [], timeZones = null) {
  const check = (valid, message) => { if (!valid) throw new Error(message); };
  check(source.length <= 65536, 'Keep the JSON under 65,536 characters.');
  const input = JSON.parse(source);
  const object = value => value && typeof value === 'object' && !Array.isArray(value);
  check(object(input), 'Expected a widget or Adaptive Card object.');
  const raw = input.type === 'AdaptiveCard';
  const widget = raw ? { title: 'Adaptive Card', id: 'card', kind: 'note', card: input } : input;
  const { kind, card } = widget;
  const feed = ['glucose', 'status', 'json', 'map', 'rss'].includes(kind);
  const inlinePng = url => typeof url === 'string' && /^data:image\/png;base64,iVBORw0KGgo[A-Za-z0-9+/]*={0,2}$/.test(url) &&
    atob(url.split(',')[1]).length <= 45000;
  const allowedImage = url => typeof url === 'string' && (Object.hasOwn(galleryArt, url) || inlinePng(url));
  const label = (key, max) => {
    const s = widget[key];
    check(typeof s === 'string' && s.trim() && s.length <= max && !/:\/\/|[\u0000-\u001f]/.test(s),
      `Provide a plain ${key} (up to ${max} characters, no URLs).`);
  };
  if (!raw) {
    const keys = ['version','id','title','kind','card','source','publicFeed','caption','seconds','hours','grid','latitude','longitude','field','format','chart','healthyValue','sampleImage','imageView','topic','location','plan'];
    for (const key of Object.keys(widget)) check(keys.includes(key), `Unknown widget field: ${key}`);
    check(widget.version === 2, 'Use version 2 (number) on the widget.');
    check(typeof widget.id === 'string' && /^[a-z][a-z0-9-]{0,47}$/.test(widget.id), 'Use a short lowercase id starting with a letter.');
    check(feed || ['timer','note','science','everyday','system','classic','copilot'].includes(kind), 'Choose a supported kind: timer, note, status, json, map, glucose, rss, everyday, system, classic, copilot or science.');
    if (kind === 'system') check(['cpu-ram','cpu-gpu-ram'].includes(widget.chart) &&
      !['source','field','latitude','longitude'].some(key => key in widget),
      'System widgets use cpu-ram or cpu-gpu-ram without a source or location.');
    if (kind === 'copilot') check(!['source','field','latitude','longitude'].some(key => key in widget),
      'Copilot widgets have no source or location.');
    if (kind === 'everyday' || 'plan' in widget) checkPlan(widget, check, timeZones);
    if (kind === 'science') {
      check(scienceCatalog.some(s => s.topic === widget.topic), 'Choose a topic from the science catalog.');
      check(!['source','field','longitude','latitude'].some(key => key in widget), 'Science uses a topic and optional location, not a source.');
      if ('location' in widget) {
        const loc = widget.location;
        check(object(loc) && Object.keys(loc).every(key => ['name','latitude','longitude','timeZone','station'].includes(key)),
          'Provide a location with name, latitude, longitude and timeZone.');
        check(typeof loc.name === 'string' && loc.name.trim() && loc.name.length <= 40 &&
          !/:\/\/|\$\{|\]\(|<|[\u0000-\u001f]/.test(loc.name), 'Use a short, plain location name.');
        check(Number.isFinite(loc.latitude) && Math.abs(loc.latitude) <= 90 &&
          Number.isFinite(loc.longitude) && Math.abs(loc.longitude) <= 180, 'Check the science location coordinates.');
        check(typeof loc.timeZone === 'string' && loc.timeZone.length <= 80 &&
          /^[A-Za-z][A-Za-z0-9_+/-]*$/.test(loc.timeZone), 'Use an IANA time zone, e.g. America/Los_Angeles.');
        if (timeZones) check(timeZones.has(loc.timeZone), 'Choose a Windows-compatible time zone from the list, using the case shown.');
        else new Intl.DateTimeFormat('en', {timeZone:loc.timeZone});
        if ('station' in loc) check(widget.topic === 'tides' && typeof loc.station === 'string' && /^[0-9]{7}$/.test(loc.station),
          'Only tides accepts a seven-digit NOAA station ID.');
      }
    } else check(!('topic' in widget || 'location' in widget), 'Only science widgets use topic and location.');
    label('title', 64);
    if (feed || 'source' in widget) label('source', 48);
    if ('publicFeed' in widget)
      check(['json','map','rss','status'].includes(kind) && typeof widget.publicFeed === 'string' &&
        feedCatalog.some(idea => idea.portable === true && idea.kind === kind && idea.feed === widget.publicFeed),
        'Use an approved public gallery feed for this widget kind or remove publicFeed.');
    if ('sampleImage' in widget) check(kind === 'map' && allowedImage(widget.sampleImage), 'Use a gallery image or small inline PNG for the preview.');
    if ('imageView' in widget) {
      const view = widget.imageView;
      check(kind === 'map' && object(view) && Object.keys(view).every(k => ['zoom','centerX','centerY'].includes(k)),
        'Use imageView with zoom and optional centerX and centerY on map snapshots only.');
      check(Number.isFinite(view.zoom) && view.zoom >= 1 && view.zoom <= 16, 'Set imageView.zoom from 1 to 16.');
      for (const key of ['centerX','centerY'])
        if (key in view) check(Number.isFinite(view[key]) && view[key] >= 0 && view[key] <= 1, `Set imageView.${key} from 0 to 1.`);
      if (view.zoom > 1 && widget.sampleImage?.startsWith('data:')) {
        const header = atob(widget.sampleImage.split(',')[1].slice(0, 32));
        const bytes = new DataView(Uint8Array.from(header, c => c.charCodeAt(0)).buffer);
        check(header.length >= 24 && header.slice(12, 16) === 'IHDR' &&
          [bytes.getUint32(16), bytes.getUint32(20)].every(n => n > 0 && n <= 4096),
          'Zoom requires a PNG sample up to 4096 pixels on each side.');
      }
    }
    if ('chart' in widget && kind !== 'system') check((kind === 'json' && ['checks','sparkline','battery','aqi','storm'].includes(widget.chart)) ||
      (kind === 'status' && widget.chart === 'checks'), 'Choose a supported chart for this feed.');
    if (kind === 'json' && widget.chart === 'checks') label('healthyValue', 80);
    else check(!('healthyValue' in widget), 'Only JSON checks use healthyValue.');
    if (kind === 'map' || 'caption' in widget) label('caption', 160);
    if (kind === 'timer' || 'seconds' in widget)
      check(Number.isInteger(widget.seconds) && widget.seconds >= (kind === 'timer' ? 1 : 0) && widget.seconds <= 86400,
        'Set seconds to a whole number from 1 to 86400.');
    if ('hours' in widget) check(Number.isInteger(widget.hours) && widget.hours >= 1 && widget.hours <= 24, 'Use 1–24 hours.');
    if ('grid' in widget) check(typeof widget.grid === 'boolean', 'Set grid to true or false.');
    if (kind === 'json' || 'field' in widget) check(typeof widget.field === 'string' && widget.field.length <= 100 &&
      /^(?:[\w-]+|\[[\w-]+=[\w.-]+\])(?:\.(?:[\w-]+|\[[\w-]+=[\w.-]+\])){0,7}$/.test(widget.field),
      'Use up to eight JSON field segments, e.g. current.temperature or routes.0.time.');
    if ('format' in widget) check(kind === 'json' && ['durationSeconds','arrivalFromSeconds','arrivalTime'].includes(widget.format) && !('chart' in widget),
      'Choose a supported route format on a JSON widget without a chart.');
    for (const [key, limit] of [['latitude',90], ['longitude',180]]) {
      if (kind === 'map' || key in widget) check(Number.isFinite(widget[key]) && Math.abs(widget[key]) <= limit, `Check ${key}.`);
    }
  }
  check(object(card) && card.type === 'AdaptiveCard' && typeof card.version === 'string' && /^1\.[0-5]$/.test(card.version),
    'Expected an AdaptiveCard with a string version from "1.0" to "1.5".');
  const fields = new Set(['title']);
  if (widget.caption) fields.add('caption');
  if (kind === 'timer') { fields.add('remaining'); fields.add('startLabel'); }
  if (kind === 'glucose') { fields.add('trend'); fields.add('range'); }
  if (feed && kind !== 'map' || kind === 'science' || kind === 'system' || widget.plan) { fields.add('value'); fields.add('time'); }
  if (kind === 'science' || widget.plan) fields.add('detail');
  const visible = new Set();
  const styles = ['type','id','size','weight','color','fontType','spacing','style','width','height','minHeight',
    'horizontalAlignment','verticalContentAlignment','lang','fallbackText','backgroundColor'];
  const bools = ['isSubtle','wrap','separator','bleed','rtl','isVisible'];
  let count = 0;
  function visit(node, parent, depth, shown, canShowSnapshot = true) {
    check(object(node) && ++count <= 128 && depth <= 24, 'Too many elements or invalid nesting.');
    const type = node.type;
    const childKey = { AdaptiveCard:'body', ColumnSet:'columns', Column:'items', Container:'items', FactSet:'facts' }[type];
    shown = shown && node.isVisible !== false && !('$when' in node);
    canShowSnapshot = canShowSnapshot && node.isVisible !== false && !['${canStart}','${running}'].includes(node.$when);
    if (parent === 'body' || parent === 'items')
      check(['TextBlock','Container','ColumnSet','Image','FactSet'].includes(type), `Unsupported element: ${type}`);
    if (parent === 'columns') check(type === 'Column', 'Use Column inside columns.');
    if (parent === 'facts') check(!type && typeof node.title === 'string' && typeof node.value === 'string', 'A fact needs title and value.');
    if (type === 'TextBlock') check(typeof node.text === 'string', 'TextBlock needs text.');
    if (type === 'Image') {
      const bound = node.url === '${image}' && (['glucose','map','science'].includes(kind) || widget.chart || widget.plan);
      check(allowedImage(node.url) || bound, 'Use a gallery image, small inline PNG or the approved image binding.');
      if (bound && (!widget.imageView || canShowSnapshot)) visible.add('image');
    }
    if (parent === 'actions') {
      check(typeof node.title === 'string', 'Actions need a title.');
      if (type === 'Action.Execute')
        check((kind === 'timer' && ['start','pause','reset'].includes(node.verb)) || ((feed || kind === 'science' || kind === 'system' || widget.plan) && node.verb === 'refresh'),
          `Unsupported ${kind} action.`);
      else if (type === 'Action.OpenUrl') {
        if (kind === 'map' && node.url === '${mapUrl}' && shown) visible.add('mapUrl');
        else {
          check(typeof node.url === 'string' && !node.url.includes('${'), 'Use a fixed public HTTPS link.');
          const link = new URL(node.url);
          check(link.protocol === 'https:' && !link.username && !link.password && !link.hash, 'Use a fixed public HTTPS link.');
        }
      } else throw new Error('Only Action.Execute and Action.OpenUrl are supported.');
    }
    if (childKey) check(Array.isArray(node[childKey]), `${type} requires a ${childKey} array.`);
    for (const [key, value] of Object.entries(node)) {
      if (key === childKey || (type === 'AdaptiveCard' && key === 'actions')) {
        check(Array.isArray(value) && (key !== 'actions' || value.length <= 5), 'Use an array of at most five actions.');
        value.forEach(child => visit(child, key, depth + 2, shown, canShowSnapshot));
      } else if (key === '$when' && type !== 'AdaptiveCard')
        check(['${showDetails}','${showImage}','${running}','${canStart}','${canRefresh}'].includes(value), 'Unknown $when condition.');
      else if (['title','value','text','altText'].includes(key)) {
        check(typeof value === 'string' && !/\]\(|:\/\/|</.test(value), 'Use plain text; links belong in Action.OpenUrl.');
        const rest = value.replace(/\$\{([a-zA-Z]+)\}/g, (_, name) => {
          check(fields.has(name), `Unavailable binding: ${name}`);
          if (shown && type === 'TextBlock' && key === 'text') visible.add(name);
          return '';
        });
        check(!rest.includes('${'), 'Only named bindings are supported.');
      } else if (key === 'url' && ['Image','Action.OpenUrl'].includes(type) || key === 'verb' && type === 'Action.Execute') continue;
      else if (bools.includes(key)) check(typeof value === 'boolean', `Expected true or false for ${key}.`);
      else if (['maxLines','width'].includes(key) && Number.isInteger(value)) check(value >= 0 && value <= 4096, `Invalid ${key}.`);
      else check((styles.includes(key) || (type === 'AdaptiveCard' && ['version','$schema'].includes(key))) &&
        typeof value === 'string' && !value.includes('${'), `Unsupported property or value: ${key}`);
    }
  }
  visit(card, 'root', raw ? 1 : 2, true);
  if (kind === 'classic') {
    const image = card.body[0];
    check(!['source','field','latitude','longitude'].some(key => key in widget) &&
      card.body.length === 1 && !card.actions?.length && image.type === 'Image' &&
      image.isVisible !== false && !image.$when && galleryArt[image.url]?.startsWith('art/classic-'),
      'Desktop Classics use one visible, packaged classic image without actions or a source. Use note for a static custom layout.');
  }
  const required = widget.chart ? ['value','time','image'] : widget.format || widget.plan ? ['value','time'] :
    ({ glucose:['value','time'], rss:['value','time'], timer:['remaining'], map:['caption','mapUrl'], science:['value','detail','time'] }[kind] || []);
  if (widget.imageView) required.push('image');
  if (widget.plan?.type === 'mouse') check(card.actions?.some(a => a.verb === 'refresh'), 'Keep the Locate action.');
  for (const key of required)
    check(visible.has(key), `Missing required visible binding: \${${key}}`);
  return widget;
}

function checkPlan(widget, check, timeZones) {
  const p = widget.plan;
  const shape = (o, keys) => o && typeof o === 'object' && !Array.isArray(o) &&
    Object.keys(o).length === keys.length && keys.every(key => Object.hasOwn(o, key));
  const plain = (s, n) => typeof s === 'string' && s.trim() && s.length <= n && !/:\/\/|\$\{|\]\(|<|[\u0000-\u001f]/.test(s);
  const zone = s => plain(s, 80) && (timeZones ? timeZones.has(s) : new Intl.DateTimeFormat('en', { timeZone:s }));
  const int = (x, min, max) => Number.isInteger(x) && x >= min && x <= max;
  const time = s => typeof s === 'string' && /^(?:[01]\d|2[0-3]):[0-5]\d$/.test(s);
  const hours = h => shape(h, ['name','timeZone','start','end']) && plain(h.name, 12) && zone(h.timeZone) &&
    time(h.start) && time(h.end) && h.start !== h.end;
  const schedule = (a, max) => Array.isArray(a) && a.length <= 24 && a[0]?.at === '00:00' &&
    a.every((v,i) => shape(v, ['at','value']) && time(v.at) && int(v.value, 0, max) && (!i || v.at > a[i - 1].at));
  const report = ['print','build','flakes','docks'].includes(p?.type);
  check(p && widget.kind === (report ? 'json' : 'everyday') && !['publicFeed','chart','latitude','longitude'].some(k => k in widget) &&
    (report || !('source' in widget || 'field' in widget)) && (p.type === 'print' ? widget.format === 'arrivalTime' : !('format' in widget)),
    'Choose an everyday plan or a matching JSON report. Only print uses arrivalTime.');
  const plan = (...keys) => shape(p, ['type', ...keys]);
  const tests = {
    call: () => plan('first','second') && hours(p.first) && hours(p.second),
    runway: () => plan('drive','mbps','reserveGB') && typeof p.drive === 'string' && /^[a-z]$/i.test(p.drive) &&
      int(p.mbps, 1, 10000) && int(p.reserveGB, 0, 100000),
    build: () => plan('budgetMB') && Number.isFinite(p.budgetMB) && p.budgetMB > 0 && p.budgetMB <= 1e6,
    mouse: plan, sound: plan, print: plan,
    sun: () => plan('site','bearing','halfAngle') && int(p.bearing, 0, 359) && int(p.halfAngle, 1, 90) &&
      shape(p.site, ['name','latitude','longitude','timeZone']) && plain(p.site.name, 40) && zone(p.site.timeZone) &&
      Number.isFinite(p.site.latitude) && Math.abs(p.site.latitude) <= 90 && Number.isFinite(p.site.longitude) && Math.abs(p.site.longitude) <= 180,
    laundry: () => plan('minutes','centsPerKwh') && int(p.minutes, 1, 720) && schedule(p.centsPerKwh, 10000),
    dinner: () => plan('serve','dishes') && time(p.serve) && Array.isArray(p.dishes) && int(p.dishes.length, 1, 5) &&
      p.dishes.every(d => shape(d, ['name','minutes']) && plain(d.name, 16) && int(d.minutes, 1, 720)),
    flakes: () => plan('test') && plain(p.test, 32),
    docks: () => plan('stationId','name') && plain(p.stationId, 64) && plain(p.name, 20),
    pool: () => plan('lanes','schedule') && int(p.lanes, 1, 16) && schedule(p.schedule, p.lanes)
  };
  check(typeof p.type === 'string' && Object.hasOwn(tests, p.type) && tests[p.type](),
    'Check the plan fields, 24-hour HH:mm times and daily changes starting at 00:00.');
}
