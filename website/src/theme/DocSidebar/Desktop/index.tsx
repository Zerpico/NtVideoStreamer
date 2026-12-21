import React from 'react';
import clsx from 'clsx';
import Link from '@docusaurus/Link';
import useBaseUrl from '@docusaurus/useBaseUrl';
import {useThemeConfig} from '@docusaurus/theme-common';
import Content from '@theme/DocSidebar/Desktop/Content';
import CollapseButton from '@theme/DocSidebar/Desktop/CollapseButton';

type Props = {
  path: string;
  sidebar: any[];
  onCollapse: () => void;
  isHidden: boolean;
};

export default React.memo(function DocSidebarDesktop({path, sidebar, onCollapse, isHidden}: Props) {
  const {
    docs: {
      sidebar: {hideable},
    },
  } = useThemeConfig();
  const logoUrl = useBaseUrl('/img/logo.png');

  return (
    <div className={clsx('nt-sidebar', isHidden && 'nt-sidebar--hidden')}>
      <div className="nt-sidebar__top">
        <Link className="nt-sidebar__brand" to="/docs/">
          <img src={logoUrl} alt="" width="22" height="22" />
          <span>NtStreamer</span>
        </Link>
      </div>
      <Content path={path} sidebar={sidebar} />
      {hideable && <CollapseButton onClick={onCollapse} />}
    </div>
  );
});
