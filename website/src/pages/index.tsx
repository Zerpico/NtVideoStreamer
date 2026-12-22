import React from 'react';
import Layout from '@theme/Layout';
import Link from '@docusaurus/Link';
import useBaseUrl from '@docusaurus/useBaseUrl';
import Translate, {translate} from '@docusaurus/Translate';
import {Diagram} from '@site/src/components/Media';
import {Cards, Card} from '@site/src/components/Cards';
import styles from './index.module.css';

const GITHUB_URL = 'https://github.com/Zerpico/NtVideoStreamer';

function GitHubIcon() {
  return (
    <svg width="18" height="18" viewBox="0 0 24 24" fill="currentColor" aria-hidden>
      <path d="M12 .3a12 12 0 0 0-3.8 23.38c.6.12.83-.26.83-.57L9 21.07c-3.34.72-4.04-1.61-4.04-1.61-.55-1.39-1.34-1.76-1.34-1.76-1.08-.74.09-.73.09-.73 1.2.09 1.83 1.24 1.83 1.24 1.07 1.83 2.8 1.3 3.49 1 .1-.78.42-1.31.76-1.61-2.66-.3-5.47-1.33-5.47-5.93 0-1.31.47-2.38 1.24-3.22-.13-.3-.54-1.52.11-3.18 0 0 1-.32 3.3 1.23a11.5 11.5 0 0 1 6 0c2.28-1.55 3.29-1.23 3.29-1.23.65 1.66.24 2.88.12 3.18.77.84 1.23 1.91 1.23 3.22 0 4.61-2.81 5.63-5.48 5.92.43.37.81 1.1.81 2.22v3.29c0 .32.22.69.83.57A12 12 0 0 0 12 .3Z" />
    </svg>
  );
}

export default function Home() {
  const logoUrl = useBaseUrl('/img/logo.png');

  return (
    <Layout
      title={translate({id: 'home.title', message: 'Документация'})}
      description={translate({
        id: 'home.description',
        message: 'NtStreamer — локальный видеосервер с веб-интерфейсом. Ранняя версия.',
      })}>
      <header className={styles.hero}>
        <div className={styles.heroInner}>
          <div className={styles.titleRow}>
            <img className={styles.logo} src={logoUrl} alt="" />
            <h1 className={styles.title}>NtStreamer</h1>
            <span className={styles.badge}>
              <Translate id="home.status">Ранняя версия</Translate>
            </span>
          </div>
          <p className={styles.lead}>
            <Translate id="home.subtitle">
              Локальный видеосервер с веб-интерфейсом: видеофайлы, веб-камеры и тестовый сигнал — в браузер, плееры
              и OBS в вашей сети.
            </Translate>
          </p>
          <div className={styles.actions}>
            <Link className="button button--primary button--lg" to="/docs/">
              <Translate id="home.start">Быстрый старт</Translate>
            </Link>
            <a
              className="button button--secondary button--lg"
              href={GITHUB_URL}
              target="_blank"
              rel="noopener noreferrer">
              <GitHubIcon />
              <Translate id="home.github">Проект на GitHub</Translate>
            </a>
          </div>
        </div>
      </header>

      <main className={styles.main}>
        <section className={`${styles.section} ${styles.about}`}>
          <h2 className={styles.sectionTitle}>
            <Translate id="home.whatTitle">Что это</Translate>
          </h2>
          <p className={styles.text}>
            <Translate id="home.whatText">
              NtStreamer — локальный видеосервер с веб-интерфейсом. Он ставится на один компьютер с Windows или Linux
              и превращает видеофайлы, веб-камеры и тестовый сигнал в потоки для браузера, плееров, OBS и сайтов в
              вашей сети. Каналы, перекодирование, медиатека, ссылки и настройки — в браузере, без ручной правки
              конфигов.
            </Translate>
          </p>
        </section>

        <section className={styles.section}>
          <Diagram id="how-it-works" />
        </section>

        <section className={`${styles.section} ${styles.about}`}>
          <h2 className={styles.sectionTitle}>
            <Translate id="home.forTitle">Для чего подходит</Translate>
          </h2>
          <ul className={styles.useList}>
            <li>
              <strong>
                <Translate id="home.use1.title">Проверить другой сервер или плеер.</Translate>
              </strong>{' '}
              <Translate id="home.use1.text">
                Отдать по RTSP поток с нужными кодеками, разрешением или частотой кадров и посмотреть, как они
                справятся.
              </Translate>
            </li>
            <li>
              <strong>
                <Translate id="home.use2.title">Проверить видеоаналитику.</Translate>
              </strong>{' '}
              <Translate id="home.use2.text">
                Запустить файл по кругу, чтобы детекции проверялись на повторяемом потоке.
              </Translate>
            </li>
            <li>
              <strong>
                <Translate id="home.use3.title">Локальные задачи.</Translate>
              </strong>{' '}
              <Translate id="home.use3.text">
                Показать камеру на других устройствах, добавить источник в OBS, вывести тестовую картинку или видео
                на страницу в сети.
              </Translate>
            </li>
          </ul>
        </section>

        <section className={`${styles.section} ${styles.about}`}>
          <h2 className={styles.sectionTitle}>
            <Translate id="home.features">Что уже есть</Translate>
          </h2>
          <ul className={styles.checkList}>
            <li>
              <Translate id="home.feature1">
                Видеофайл по кругу, веб-камера или карта захвата с микрофоном и тестовая картинка.
              </Translate>
            </li>
            <li>
              <Translate id="home.feature2">Встроенный плеер, HLS, DASH, RTSP и RTMP.</Translate>
            </li>
            <li>
              <Translate id="home.feature3">Перекодирование: NVIDIA, Intel или процессор.</Translate>
            </li>
            <li>
              <Translate id="home.feature4">
                Каналы, медиатека, статистика и настройки в браузере; служба Windows и Linux.
              </Translate>
            </li>
          </ul>
          <p className={styles.note}>
            <Translate id="home.plansNote">
              Входящие RTSP/RTMP-потоки и публикация на YouTube, Twitch и другие RTMP-приёмники пока в планах.
            </Translate>{' '}
            <Link to="/docs/roadmap">
              <Translate id="home.plansLink">Планы</Translate>
            </Link>
          </p>
        </section>

        <section className={styles.section}>
          <Cards>
            <Card to="/docs/install" icon="💻" title={<Translate id="home.card.install">Установка</Translate>}>
              <Translate id="home.card.install.text">Windows и Linux; служба запускается с системой.</Translate>
            </Card>
            <Card to="/docs/channels" icon="🎬" title={<Translate id="home.card.channels">Каналы</Translate>}>
              <Translate id="home.card.channels.text">Источники, перекодирование и ссылки.</Translate>
            </Card>
            <Card to="/docs/watch" icon="📺" title={<Translate id="home.card.watch">Просмотр</Translate>}>
              <Translate id="home.card.watch.text">Браузер, плееры и ваш сайт.</Translate>
            </Card>
          </Cards>
        </section>
      </main>
    </Layout>
  );
}
