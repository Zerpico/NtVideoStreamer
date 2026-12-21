import React from 'react';
import clsx from 'clsx';
import {usePluginData} from '@docusaurus/useGlobalData';
import useDocusaurusContext from '@docusaurus/useDocusaurusContext';
import useBaseUrl from '@docusaurus/useBaseUrl';
import Translate from '@docusaurus/Translate';
import media from '@site/media.json';

type Kind = 'screen' | 'diagram';

type MediaEntry = {
  kind: Kind;
  caption: {ru: string; en?: string};
  brief: string;
};

const registry = media as Record<string, MediaEntry>;

const folders: Record<Kind, string> = {screen: 'screens', diagram: 'diagrams'};
const extensions: Record<Kind, string[]> = {
  screen: ['png', 'webp', 'jpg'],
  diagram: ['svg', 'png'],
};

/** Файл картинки, который уже лежит в static/img: для английского сначала ищется своя версия. */
function useMediaFile(id: string, kind: Kind): string | undefined {
  const {files} = usePluginData('media-registry') as {files: string[]};
  const {
    i18n: {currentLocale, defaultLocale},
  } = useDocusaurusContext();
  const dir = folders[kind];
  const candidates = [
    ...(currentLocale !== defaultLocale ? extensions[kind].map((ext) => `${dir}/${currentLocale}/${id}.${ext}`) : []),
    ...extensions[kind].map((ext) => `${dir}/${id}.${ext}`),
  ];
  return candidates.find((file) => files.includes(file));
}

type Props = {
  /** Ключ из media.json. */
  id: string;
  /** Подпись вместо той, что в media.json. */
  caption?: string;
  /** Ширина картинки, например 480 или "60%". */
  width?: number | string;
};

function Media({id, caption, width, kind}: Props & {kind: Kind}) {
  const {
    i18n: {currentLocale},
  } = useDocusaurusContext();
  const entry = registry[id];
  const file = useMediaFile(id, kind);
  const src = useBaseUrl(file ? `/img/${file}` : '/');

  if (!entry) {
    throw new Error(`Картинки «${id}» нет в website/media.json`);
  }
  if (entry.kind !== kind) {
    throw new Error(`«${id}» в media.json описан как ${entry.kind}, а вставлен как ${kind}`);
  }

  const text = caption ?? (currentLocale === 'ru' ? entry.caption.ru : entry.caption.en ?? entry.caption.ru);

  return (
    <figure className={clsx('media-figure', `media-figure--${kind}`)}>
      {file ? (
        <img src={src} alt={text} loading="lazy" style={width ? {width} : undefined} />
      ) : (
        <div className="media-placeholder" role="img" aria-label={text}>
          <span className="media-placeholder__icon" aria-hidden>
            {kind === 'screen' ? '📸' : '🗺️'}
          </span>
          <span>
            <span className="media-placeholder__title">
              {kind === 'screen' ? (
                <Translate id="media.placeholder.screen">Здесь будет скриншот</Translate>
              ) : (
                <Translate id="media.placeholder.diagram">Здесь будет схема</Translate>
              )}
              : {text}
            </span>
            {currentLocale === 'ru' && <span className="media-placeholder__brief">{entry.brief}</span>}
            <code>
              static/img/{folders[kind]}/{id}.{extensions[kind][0]}
            </code>
          </span>
        </div>
      )}
      {file && <figcaption>{text}</figcaption>}
    </figure>
  );
}

/** Скриншот интерфейса. Пока файла нет - серая рамка с описанием, что снять. */
export function Screenshot(props: Props) {
  return <Media {...props} kind="screen" />;
}

/** Схема (SVG/PNG). Пока файла нет - серая рамка с описанием, что нарисовать. */
export function Diagram(props: Props) {
  return <Media {...props} kind="diagram" />;
}
