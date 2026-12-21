import React, {type ReactNode} from 'react';
import Link from '@docusaurus/Link';

const glyphs: Record<string, string> = {
  '📷': 'M3 7h4l2-3h6l2 3h4v13H3z M16 13a4 4 0 1 1-8 0 4 4 0 0 1 8 0z',
  '🛡️': 'M12 3l8 3v6c0 4-4 7-8 10-4-3-8-6-8-10V6z M8 12l3 3 5-6',
  '🔁': 'M4 10V7h15l-3-3 M20 14v4H5l3 3 M16 10l3-3 M8 15l-3 3',
  '🎥': 'M3 6h12v12H3z M15 10l6-3v10l-6-3',
  '🌐': 'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0z M3 12h18 M12 3q-8 9 0 18 8-9 0-18z',
  '🧪': 'M9 3h6 M10 3v7L4 19q-1 2 2 2h12q3 0 2-2l-6-9V3 M8 15h8',
  '💻': 'M4 4h16v13H4z M2 20h20',
  '🎬': 'M3 6h18v14H3z M3 10h18 M7 6l-3 4 M13 6l-3 4 M19 6l-3 4',
  '📺': 'M3 4h18v13H3z M12 17v3 M8 20h8 M10 8l5 3-5 3z',
  '🚀': 'M6 17L18 5 M9 5h9v9',
  '🛠️': 'M14 4a5 5 0 0 0-5 7L3 17a2.8 2.8 0 0 0 4 4l7-7a5 5 0 0 0 6-7l-4 4-3-3 4-4z',
};

export function Cards({children}: {children: ReactNode}) {
  return <div className="nt-cards">{children}</div>;
}

type CardProps = {
  to: string;
  title: ReactNode;
  icon?: string;
  children?: ReactNode;
};

export function Card({to, title, icon, children}: CardProps) {
  return (
    <Link className="nt-card" to={to}>
      {icon && (
        <span className="nt-card__icon" aria-hidden>
          {glyphs[icon] ? <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round"><path d={glyphs[icon]} /></svg> : icon}
        </span>
      )}
      <span className="nt-card__title">{title}</span>
      {children && <span className="nt-card__text">{children}</span>}
    </Link>
  );
}
