import type {SidebarsConfig} from '@docusaurus/plugin-content-docs';

const page = (id: string) => ({type: 'doc' as const, id, className: `nt-nav nt-nav--${id}`});

const group = (label: string, className: string, ids: string[]) => ({
  type: 'category' as const,
  label,
  className: `nt-group ${className}`,
  collapsible: false,
  items: ids.map(page),
});

const sidebars: SidebarsConfig = {
  docs: [
    group('Начало работы', 'nt-group--start', ['intro', 'quick-start', 'install']),
    group('Руководство', 'nt-group--guide', ['channels', 'transcoding', 'watch', 'server']),
    group('Справочник', 'nt-group--reference', ['config', 'api']),
    group('Помощь и планы', 'nt-group--help', ['troubleshooting', 'roadmap']),
  ],
};

export default sidebars;
