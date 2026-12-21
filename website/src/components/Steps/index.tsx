import React, {type ReactNode} from 'react';

/** Нумерованная процедура: оберните обычный нумерованный список markdown. */
export default function Steps({children}: {children: ReactNode}) {
  return <div className="steps">{children}</div>;
}
