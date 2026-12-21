import React from 'react';
import Translate from '@docusaurus/Translate';

/** Метка недописанной страницы. Уберите, когда страница готова. */
export default function Draft() {
  return (
    <p className="nt-draft">
      <Translate id="draft.notice">🚧 Страница готовится. Скоро здесь появится подробное описание.</Translate>
    </p>
  );
}
