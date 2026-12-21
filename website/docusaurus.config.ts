import {themes as prismThemes} from 'prism-react-renderer';
import type {Config} from '@docusaurus/types';
import type * as Preset from '@docusaurus/preset-classic';

// Сайт пока не публикуется: url и baseUrl - заглушки для локального запуска.
const config: Config = {
  title: 'NtStreamer',
  tagline: 'Трансляция видео с файлов и камер в локальной сети',
  favicon: 'img/favicon.ico',

  url: 'http://localhost',
  baseUrl: '/',

  onBrokenLinks: 'throw',
  onBrokenAnchors: 'throw',
  markdown: {
    hooks: {
      onBrokenMarkdownLinks: 'throw',
      onBrokenMarkdownImages: 'throw',
    },
  },

  i18n: {
    defaultLocale: 'ru',
    locales: ['ru', 'en'],
    localeConfigs: {
      ru: {label: 'Русский', htmlLang: 'ru-RU'},
      en: {label: 'English', htmlLang: 'en-US'},
    },
  },

  presets: [
    [
      'classic',
      {
        docs: {
          routeBasePath: 'docs',
          sidebarPath: './sidebars.ts',
          showLastUpdateTime: false,
          breadcrumbs: true,
        },
        blog: false,
        theme: {
          customCss: './src/css/custom.css',
        },
      } satisfies Preset.Options,
    ],
  ],

  plugins: ['./plugins/media-registry.ts', 'docusaurus-plugin-image-zoom'],

  themes: [
    [
      '@easyops-cn/docusaurus-search-local',
      {
        hashed: true,
        language: ['ru', 'en'],
        indexBlog: false,
        indexPages: false,
        docsRouteBasePath: '/docs',
        highlightSearchTermsOnTargetPage: true,
        searchResultLimits: 10,
        searchBarShortcut: true,
        searchBarShortcutHint: true,
      },
    ],
  ],

  themeConfig: {
    image: 'img/social-card.png',
    colorMode: {
      defaultMode: 'light',
      respectPrefersColorScheme: true,
    },
    docs: {
      sidebar: {
        hideable: false,
        autoCollapseCategories: false,
      },
    },
    tableOfContents: {
      minHeadingLevel: 2,
      maxHeadingLevel: 3,
    },
    navbar: {
      title: 'NtStreamer',
      logo: {
        alt: 'NtStreamer',
        src: 'img/logo.png',
      },
      items: [
        {
          type: 'html',
          position: 'right',
          value:
            '<a class="nt-navbar-github" href="https://github.com/Zerpico/NtVideoStreamer" target="_blank" rel="noopener noreferrer" aria-label="GitHub" title="GitHub: исходный код NtStreamer"><svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M12 .3a12 12 0 0 0-3.8 23.38c.6.12.83-.26.83-.57L9 21.07c-3.34.72-4.04-1.61-4.04-1.61-.55-1.39-1.34-1.76-1.34-1.76-1.08-.74.09-.73.09-.73 1.2.09 1.83 1.24 1.83 1.24 1.07 1.83 2.8 1.3 3.49 1 .1-.78.42-1.31.76-1.61-2.66-.3-5.47-1.33-5.47-5.93 0-1.31.47-2.38 1.24-3.22-.13-.3-.54-1.52.11-3.18 0 0 1-.32 3.3 1.23a11.5 11.5 0 0 1 6 0c2.28-1.55 3.29-1.23 3.29-1.23.65 1.66.24 2.88.12 3.18.77.84 1.23 1.91 1.23 3.22 0 4.61-2.81 5.63-5.48 5.92.43.37.81 1.1.81 2.22v3.29c0 .32.22.69.83.57A12 12 0 0 0 12 .3Z"/></svg></a>',
        },
        {type: 'localeDropdown', position: 'right', className: 'nt-navbar-locale'},
      ],
    },
    footer: {
      style: 'light',
      links: [
        {
          title: 'Начало работы',
          items: [
            {label: 'Что такое NtStreamer', to: '/docs/'},
            {label: 'Быстрый старт', to: '/docs/quick-start'},
            {label: 'Установка', to: '/docs/install'},
          ],
        },
        {
          title: 'Помощь',
          items: [
            {label: 'Решение проблем', to: '/docs/troubleshooting'},
            {label: 'Файл конфигурации', to: '/docs/config'},
          ],
        },
        {
          title: 'Проект',
          items: [
            {label: 'Планы', to: '/docs/roadmap'},
            {label: 'Исходный код', href: 'https://github.com/Zerpico/NtVideoStreamer'},
          ],
        },
      ],
      copyright: `© ${new Date().getFullYear()} NtStreamer`,
    },
    zoom: {
      selector: '.markdown img, .media-figure img',
      background: {
        light: 'rgb(255, 255, 255)',
        dark: 'rgb(27, 27, 29)',
      },
    },
    prism: {
      theme: prismThemes.github,
      darkTheme: prismThemes.vsDark,
      additionalLanguages: ['powershell', 'bash', 'json', 'ini'],
    },
  } satisfies Preset.ThemeConfig,
};

export default config;
