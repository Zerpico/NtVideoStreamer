import fs from 'node:fs';
import path from 'node:path';
import type {LoadContext, Plugin} from '@docusaurus/types';

/**
 * Список картинок в static/img для компонентов <Screenshot> и <Diagram>: есть файл - показываем его,
 * нет - заглушку с описанием из media.json. Новые файлы подхватываются без перезапуска `npm start`.
 */
export default function mediaRegistry(context: LoadContext): Plugin<string[]> {
  const imgDir = path.join(context.siteDir, 'static', 'img');

  return {
    name: 'media-registry',

    async loadContent() {
      return listFiles(imgDir).map((file) => path.relative(imgDir, file).split(path.sep).join('/'));
    },

    async contentLoaded({content, actions}) {
      actions.setGlobalData({files: content});
    },

    getPathsToWatch() {
      return [path.join(imgDir, '**', '*')];
    },
  };
}

function listFiles(dir: string): string[] {
  if (!fs.existsSync(dir)) return [];
  return fs.readdirSync(dir, {withFileTypes: true}).flatMap((entry) => {
    const full = path.join(dir, entry.name);
    return entry.isDirectory() ? listFiles(full) : [full];
  });
}
