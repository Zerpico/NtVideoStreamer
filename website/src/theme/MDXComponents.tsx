import type {ComponentProps} from 'react';
import MDXComponents from '@theme-original/MDXComponents';
import {Screenshot, Diagram} from '@site/src/components/Media';
import Steps from '@site/src/components/Steps';
import {Cards, Card} from '@site/src/components/Cards';
import Draft from '@site/src/components/Draft';

// Компоненты, доступные на любой странице без import.
export default {
  ...MDXComponents,
  table: (props: ComponentProps<'table'>) => (
    <div className="nt-table-wrap">
      <table {...props} />
    </div>
  ),
  Screenshot,
  Diagram,
  Steps,
  Cards,
  Card,
  Draft,
};
