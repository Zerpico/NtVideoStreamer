import React from 'react';
import Layout from '@theme/Layout';
import Link from '@docusaurus/Link';
import useBaseUrl from '@docusaurus/useBaseUrl';
import Translate, {translate} from '@docusaurus/Translate';
import {Diagram, Screenshot} from '@site/src/components/Media';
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
              Локальный видеосервер с веб-интерфейсом: видеофайлы, веб-камеры и тестовые потоки для браузера,
              плееров и других программ в вашей сети.
            </Translate>
          </p>
          <p className={styles.note}>
            <Translate id="home.statusNote">
              Проект в ранней версии. Ниже — что уже работает, для каких задач это можно применять и что планируется.
            </Translate>
          </p>
          <div className={styles.actions}>
            <Link className="button button--primary button--lg" to="/docs/quick-start">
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
        <section className={styles.section}>
          <h2 className={styles.sectionTitle}>
            <Translate id="home.usecases">Зачем он нужен</Translate>
          </h2>
          <p className={styles.sectionLead}>
            <Translate id="home.usecases.lead">
              NtStreamer не заменяет универсальные медиасерверы — возможностей у него пока немного. Он полезен там,
              где нужен управляемый поток для проверки или локальной задачи.
            </Translate>
          </p>
          <Cards>
            <Card
              to="/docs/channels"
              icon="🎥"
              title={<Translate id="home.usecase.server">Проверка другого сервера или плеера</Translate>}>
              <Translate id="home.usecase.server.text">
                Отдайте по RTSP поток с необычными кодеками, разрешением или частотой кадров и посмотрите, как он
                справится с приёмом.
              </Translate>
            </Card>
            <Card
              to="/docs/channels"
              icon="🔁"
              title={<Translate id="home.usecase.analytics">Повторяемый поток для видеоаналитики</Translate>}>
              <Translate id="home.usecase.analytics.text">
                Запустите видеофайл по кругу: детекции проверяются на одном и том же материале, а не на случайных
                кадрах.
              </Translate>
            </Card>
            <Card
              to="/docs/channels"
              icon="📷"
              title={<Translate id="home.usecase.camera">Камера на других устройствах</Translate>}>
              <Translate id="home.usecase.camera.text">
                Веб-камера подключена к одному компьютеру, а смотреть можно с ноутбука или телефона в той же сети.
              </Translate>
            </Card>
            <Card
              to="/docs/channels"
              icon="🧪"
              title={<Translate id="home.usecase.test">Тестовая картинка без файла и камеры</Translate>}>
              <Translate id="home.usecase.test.text">
                Генератор рисует тестовый сигнал с выбранным разрешением, частотой кадров и кодеком.
              </Translate>
            </Card>
            <Card
              to="/docs/watch"
              icon="🎬"
              title={<Translate id="home.usecase.obs">Источник для OBS</Translate>}>
              <Translate id="home.usecase.obs.text">
                Канал с другого компьютера добавляется в OBS как медиаисточник.
              </Translate>
            </Card>
            <Card
              to="/docs/watch"
              icon="🌐"
              title={<Translate id="home.usecase.site">Видео на локальной странице</Translate>}>
              <Translate id="home.usecase.site.text">
                HLS и DASH для внутреннего портала или страницы в вашей сети.
              </Translate>
            </Card>
          </Cards>
        </section>

        <section className={`${styles.section} ${styles.split}`}>
          <div>
            <h2 className={styles.sectionTitle}>
              <Translate id="home.interface.title">Интерфейс вместо конфигов</Translate>
            </h2>
            <p className={styles.sectionLead}>
              <Translate id="home.interface.text">
                В отличие от серверов, которые настраиваются конфигурационными файлами и сторонними утилитами, в
                NtStreamer основные действия собраны в одном веб-интерфейсе.
              </Translate>
            </p>
            <ul className={styles.checkList}>
              <li>
                <Translate id="home.interface.point1">
                  Источник, кодеки и перекодирование выбираются в мастере канала.
                </Translate>
              </li>
              <li>
                <Translate id="home.interface.point2">
                  Медиатека, состояние канала и ссылки для просмотра — на соседних страницах.
                </Translate>
              </li>
              <li>
                <Translate id="home.interface.point3">
                  Порты и остальные параметры сервера доступны в настройках.
                </Translate>
              </li>
            </ul>
            <p className={styles.mutedNote}>
              <Translate id="home.interface.note">
                Конфигурационный файл остаётся, но для повседневной работы его не нужно редактировать вручную. При
                этом возможностей у NtStreamer пока меньше, чем у зрелых серверов.
              </Translate>
            </p>
          </div>
          <div className={styles.preview}>
            <Screenshot id="overview" />
          </div>
        </section>

        <section className={styles.section}>
          <h2 className={styles.sectionTitle}>
            <Translate id="home.how.title">Как устроено</Translate>
          </h2>
          <p className={styles.sectionLead}>
            <Translate id="home.how.lead">
              Источник попадает в канал, при необходимости перекодируется и раздаётся сразу по нескольким адресам.
            </Translate>
          </p>
          <Diagram id="how-it-works" />
        </section>

        <section className={`${styles.section} ${styles.statusGrid}`}>
          <div className={styles.panel}>
            <h2 className={styles.panelTitle}>
              <Translate id="home.now.title">Что уже работает</Translate>
            </h2>
            <ul className={styles.checkList}>
              <li>
                <Translate id="home.now.point1">
                  Видеофайл по кругу, веб-камера или карта захвата с микрофоном и тестовая картинка.
                </Translate>
              </li>
              <li>
                <Translate id="home.now.point2">
                  Встроенный плеер в браузере, HLS, DASH, RTSP и RTMP.
                </Translate>
              </li>
              <li>
                <Translate id="home.now.point3">
                  Перекодирование на видеокарте NVIDIA, Intel или процессоре.
                </Translate>
              </li>
              <li>
                <Translate id="home.now.point4">
                  Медиатека, статистика и настройки в одном веб-интерфейсе.
                </Translate>
              </li>
              <li>
                <Translate id="home.now.point5">Служба Windows и Linux; FFmpeg уже включён.</Translate>
              </li>
            </ul>
          </div>
          <div className={`${styles.panel} ${styles.panelFuture}`}>
            <h2 className={styles.panelTitle}>
              <Translate id="home.future.title">В будущем</Translate>
            </h2>
            <p>
              <Translate id="home.future.text">
                Планируется публикация трансляций на YouTube, Twitch и другие RTMP-приёмники, а также новые
                возможности сервера.
              </Translate>
            </p>
            <p className={styles.panelLink}>
              <Link to="/docs/roadmap">
                <Translate id="home.future.link">Что планируется — в разделе «Планы»</Translate>
              </Link>
            </p>
          </div>
        </section>

        <div className={styles.repo}>
          <span>
            <Translate id="home.repo.text">С проектом можно ознакомиться на GitHub.</Translate>
          </span>
          <a href={GITHUB_URL} target="_blank" rel="noopener noreferrer">
            <GitHubIcon />
            github.com/Zerpico/NtVideoStreamer
          </a>
        </div>
      </main>
    </Layout>
  );
}
