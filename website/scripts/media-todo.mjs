// Пересобирает MEDIA_TODO.md: какие скриншоты и схемы ещё нужны, где они стоят и что на них показать.
// Запуск: npm run media
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';

const siteDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const imgDir = path.join(siteDir, 'static', 'img');
const docDirs = [
  {locale: 'ru', dir: path.join(siteDir, 'docs')},
  {locale: 'en', dir: path.join(siteDir, 'i18n', 'en', 'docusaurus-plugin-content-docs', 'current')},
];
const folders = {screen: 'screens', diagram: 'diagrams'};
const extensions = {screen: ['png', 'webp', 'jpg'], diagram: ['svg', 'png']};

const media = JSON.parse(fs.readFileSync(path.join(siteDir, 'media.json'), 'utf8'));

function listFiles(dir) {
  if (!fs.existsSync(dir)) return [];
  return fs.readdirSync(dir, {withFileTypes: true}).flatMap((entry) => {
    const full = path.join(dir, entry.name);
    return entry.isDirectory() ? listFiles(full) : [full];
  });
}

function findFile(kind, id, locale) {
  const sub = locale ? `${folders[kind]}/${locale}` : folders[kind];
  return extensions[kind].map((ext) => `${sub}/${id}.${ext}`).find((rel) => fs.existsSync(path.join(imgDir, rel)));
}

// Где каждая картинка стоит в тексте.
const usage = new Map();
const unknown = [];
for (const {locale, dir} of docDirs) {
  for (const file of listFiles(dir).filter((f) => /\.mdx?$/.test(f))) {
    const text = fs.readFileSync(file, 'utf8');
    for (const match of text.matchAll(/<(Screenshot|Diagram)\s+[^>]*id="([^"]+)"/g)) {
      const id = match[2];
      const page = `${locale}: ${path.relative(dir, file).split(path.sep).join('/')}`;
      if (!media[id]) unknown.push(`\`${id}\` — ${page}`);
      if (!usage.has(id)) usage.set(id, []);
      usage.get(id).push(page);
    }
  }
}

const rows = Object.entries(media).map(([id, entry]) => ({
  id,
  ...entry,
  file: findFile(entry.kind, id),
  enFile: entry.kind === 'screen' ? findFile(entry.kind, id, 'en') : undefined,
  pages: usage.get(id) ?? [],
}));

const escape = (text) => text.replace(/\|/g, '\\|');
const section = (kind, title) => {
  const items = rows.filter((row) => row.kind === kind);
  const done = items.filter((row) => row.file).length;
  const lines = [`## ${title} — готово ${done} из ${items.length}`, ''];
  for (const row of items) {
    const target = `static/img/${folders[kind]}/${row.id}.${extensions[kind][0]}`;
    lines.push(`### ${row.file ? '✅' : '⬜'} \`${row.id}\` — ${escape(row.caption.ru)}`);
    lines.push('');
    lines.push(`- **Файл:** \`${row.file ? `static/img/${row.file}` : target}\``);
    if (kind === 'screen') {
      lines.push(
        `- **Английская версия (необязательно):** \`static/img/screens/en/${row.id}.png\`${row.enFile ? ' ✅' : ''}`,
      );
    }
    lines.push(`- **Что показать:** ${row.brief}`);
    lines.push(`- **Где стоит:** ${row.pages.length ? row.pages.join(', ') : '_пока нигде_'}`);
    lines.push('');
  }
  return lines.join('\n');
};

const total = rows.length;
const ready = rows.filter((row) => row.file).length;
const output = [
  '# Скриншоты и схемы для документации',
  '',
  '> Файл создаётся командой `npm run media` — не правьте его вручную. Описания картинок лежат в `media.json`.',
  '',
  `Готово **${ready} из ${total}**.`,
  '',
  '**Скриншоты:** PNG, окно браузера около 1440×900, масштаб 100 %, светлая тема, без личных данных;',
  'обрежьте до содержимого (без вкладок и панели браузера, если они не важны). Английская версия',
  'нужна, только если на русской есть заметный русский текст: без неё на английских страницах',
  'покажется русский скриншот.',
  '',
  '**Схемы:** SVG (лучше) или PNG, ширина около 1200, белый или прозрачный фон.',
  '',
  'Положите файл с нужным именем — при запущенном `npm start` страница обновится сама.',
  '',
  unknown.length ? `## ⚠ Нет в media.json\n\n${unknown.map((line) => `- ${line}`).join('\n')}\n` : '',
  section('diagram', 'Схемы'),
  section('screen', 'Скриншоты'),
]
  .filter(Boolean)
  .join('\n');

fs.writeFileSync(path.join(siteDir, 'MEDIA_TODO.md'), output);
console.log(`MEDIA_TODO.md: готово ${ready} из ${total}${unknown.length ? `, неизвестных id: ${unknown.length}` : ''}`);
if (unknown.length) process.exitCode = 1;
