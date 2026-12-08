# Матриця простежуваності архітектури (Traceability Matrix)

Архітектурний зріз вимог: кожен рядок пов'язує вимогу з компонентами, що реалізують її поведінку, і проєктним рішенням (механізм + посилання на `high-level-design.md`). Реєстр вимог — `docs/requirements/rtm.md`.

`Компонент(и)` — лише компоненти, чию поведінку вимога обмежує або спостерігає; спільні шляхи не дублюються.<br>
`Проєктне рішення` — обраний механізм, не переказ вимоги. Компоненти названо скорочено, деталі — за `§`-посиланнями.<br>
`Метод верифікації` — спосіб перевірки вимоги: FR — модульний (логіка компонента) та інтеграційний (взаємодія); NFR — спеціальні методи (навантаження, вимірювання, хаос, аудит, відновлення, юзабіліті, покриття).

| ID | Опис | Компонент(и) | Проєктне рішення | Метод верифікації |
| --- | --- | --- | --- | --- |
| FR-001 | Збір та стандартизація вакансій | Job Parser Service<br>Job Ingestion & Normalization Service<br>Data Repositories<br>Relational Database | BackgroundService-конвеєр Parser → Ingestion → репозиторії (§3.4.1, §3.4.2) | Модульний тест<br>Інтеграційний тест |
| FR-002 | Обробка запитів ШІ-асистентом | UI Components<br>HTTP Gateway Service<br>AI Consultant Service<br>Storage Service | REST/JSON через Gateway (JWT Bearer)<br>промпт-контекст через Storage<br>зовнішній LLM API (§3.2, §3.3.5, §3.1) | Інтеграційний тест |
| FR-003 | Ринкова аналітика | UI Components<br>HTTP Gateway Service<br>Analytics & Statistics Service<br>Storage Service<br>Cache Service | Обчислення в Analytics<br>звіти Cache-Aside (§3.3.4) | Модульний тест<br>Інтеграційний тест |
| FR-004 | Фільтрація та пошук | UI Components<br>HTTP Gateway Service<br>Storage Service<br>Cache Service<br>Data Repositories<br>Relational Database | Читання через Storage Service з Cache-Aside (§3.3.2, §3.3.3) | Модульний тест<br>Інтеграційний тест |
| FR-005 | Збереження вакансій | UI Components<br>HTTP Gateway Service<br>Storage Service<br>Data Repositories<br>Relational Database | Запис через Storage Service у DB через репозиторії (§3.3.3) | Інтеграційний тест |
| FR-006 | Індивідуальні рекомендації | UI Components<br>HTTP Gateway Service<br>Analytics & Statistics Service<br>Storage Service | On-demand ранжування в Analytics<br>списки не кешуються (§3.3.4) | Модульний тест<br>Інтеграційний тест |
| FR-007 | Особиста статистика користувача | UI Components<br>HTTP Gateway Service<br>Analytics & Statistics Service<br>Storage Service<br>Cache Service | Агрегація в Analytics<br>звіти Cache-Aside (§3.3.4) | Модульний тест<br>Інтеграційний тест |
| FR-008 | Розділення між ролями | UI Components<br>HTTP Gateway Service<br>Authentication Service | JWT Bearer через Gateway (401/403)<br>рольові політики в Auth (§3.3.1, §3.2) | Інтеграційний тест |
| FR-009 | Збереження контексту ШІ-чату | AI Consultant Service<br>Storage Service | Сесійна історія в Storage<br>підстановка контексту в промпт (§3.3.5) | Модульний тест<br>Інтеграційний тест |
| FR-010 | Аналіз вакансії через ШІ | UI Components<br>HTTP Gateway Service<br>AI Consultant Service<br>Storage Service | Промпт-аналіз через Storage-контекст (§3.3.5) | Інтеграційний тест |
| FR-011 | Пагінація каталогу вакансій | UI Components<br>HTTP Gateway Service<br>Storage Service<br>Cache Service<br>Data Repositories<br>Relational Database | Сторінкова видача через Storage<br>Cache-Aside (§3.3.2, §3.3.3) | Модульний тест<br>Інтеграційний тест |
| FR-012 | Імпорт та експорт даних про вакансії | UI Components<br>HTTP Gateway Service<br>Storage Service<br>Job Ingestion & Normalization Service<br>Data Repositories<br>Relational Database | Файловий обмін через Storage<br>імпорт через Ingestion-конвеєр (§3.4.2) | Модульний тест<br>Інтеграційний тест |
| FR-013 | Імпорт та експорт прогресу/статистики | UI Components<br>HTTP Gateway Service<br>Storage Service<br>Data Repositories<br>Relational Database | Файловий обмін профілю через Storage Service (§3.3.3) | Модульний тест<br>Інтеграційний тест |
| FR-014 | Автентифікація та авторизація (JWT) | UI Components<br>HTTP Gateway Service<br>Authentication Service<br>Security Service<br>Data Repositories<br>Relational Database | Реєстрація/вхід в Auth, хеш пароля в Security<br>access-JWT (HS256, 15 хв) і рольові політики (§3.3, §3.4) | Модульний тест<br>Інтеграційний тест |
| FR-015 | Збереження адреси користувача в профілі | UI Components<br>HTTP Gateway Service<br>User Profile Service<br>Data Repositories<br>Relational Database | `user_id` лише з JWT, upsert у `UserPersonalData`<br>читання/запис через ProfileController (§3.3, §3.5) | Модульний тест<br>Інтеграційний тест |
| FR-016 | Геокодування та розрахунок відстані | UI Components<br>HTTP Gateway Service<br>Geo Location Service<br>Data Repositories<br>Relational Database | Photon → Wikipedia fallback із кешем `GeoLocationCache`<br>OSRM → гаверсини на клієнті (§3.1, §3.4, §3.5) | Модульний тест<br>Інтеграційний тест |
| FR-017 | Одночасний мультисайтовий парсинг (1–4 сайти) | UI Components (Catalog)<br>HTTP Gateway Service<br>SiteSearchesController<br>SiteSearchService<br>SiteCrawler / BrowserFetcher | Паралельний `POST /api/v1/site-searches/batch` із незалежними фільтрами на сайт, per-site семафорами, ізоляцією збоїв та `SiteSearchCache` (§3.3, §3.5) | Модульний тест<br>Інтеграційний тест |
| FR-018 | Повна база вакансій і крос-сайтова фільтрація | UI Components (DatabasePage)<br>DatabaseViewModel<br>VacanciesController<br>VacancyService<br>EfVacancyRepository | Окрема вкладка «База вакансій», повне завантаження 4 сайтів, максимальна крос-сайтова фільтрація, 13 сортувань, JSON експорт/імпорт (§3.2, §3.3) | Модульний тест<br>Інтеграційний тест |
| FR-019 | Офлайн-режим та двостороння синхронізація БД вакансій | ClientWaterfallDbContext<br>EfLocalVacancyStore<br>VacancySyncService<br>OfflineSiteCollector<br>VacanciesController / EfVacancyRepository | Локальна SQLite з `IsSynced`/`SyncState`, прямий офлайн-збір DOU/Djinni, пакетний `POST /api/v1/vacancies/sync` із дедуплікацією та Last-Write-Wins (§3.2, §3.3, §3.5) | Модульний тест<br>Інтеграційний тест |
| PERF-001 | Каталог 20 вакансій <1с, 95%, 10k записів | UI Components<br>HTTP Gateway Service<br>Storage Service<br>Cache Service<br>Data Repositories<br>Relational Database | Cache-Aside + TTL<br>In-Memory (§3.3.2) | Навантажувальний тест |
| PERF-002 | ШІ: індикатор ≤1с, відповідь ≤40с, 90% | UI Components<br>HTTP Gateway Service<br>AI Consultant Service<br>Storage Service | Негайний ack (UI/Gateway)<br>контекст і історія через Storage (§3.3.5) | Вимірювання часу відгуку |
| PERF-003 | Парсинг ≥500 вакансій/10 хв, ≤2 req/s | Job Parser Service<br>Job Ingestion & Normalization Service | Rate-limited фоновий парсинг (§3.4.1) | Вимірювання пропускної здатності |
| REL-001 | 1 джерело down → решта + кеш ≤12 год з міткою | UI Components<br>HTTP Gateway Service<br>Storage Service<br>Cache Service<br>Job Parser Service<br>Job Ingestion & Normalization Service<br>Data Repositories<br>Relational Database | Ізоляція відмов за джерелами<br>stale-cache з міткою `last_refreshed_at` і прапорцем `is_stale_cache` (§3.4.1, §3.3.2) | Хаос-експеримент + автоматизовані тести межі 12 год (`VacancyCacheServiceTests`) і клієнтської позначки (`DatabaseViewModelTests`) |
| REL-002 | Crash → відновлення ≤10с без втрат | UI Components<br>HTTP Gateway Service<br>Storage Service<br>Data Repositories<br>Relational Database | Синхронний запис Storage→DB (§3.3.3) | Тест відновлення |
| SEC-001 | bcrypt/AES-256, 0 секретів у plaintext | Authentication Service<br>Security Service<br>AesDataProtector (api)<br>Storage Service<br>Data Repositories<br>Relational Database | Хешування — SecurityService (PBKDF2), оборотне шифрування — IDataProtector/AesDataProtector (AES-256-GCM, ключ Security:EncryptionKey); застосовано до UserPersonalData.Address (§3.3.6, §3.3.1) | Аудит безпеки (TP-13: паролі + шифротекст адрес) |
| USE-001 | 90% новачків: пошук → фільтрація → збереження за 2 хвилини | UI Components<br>HTTP Gateway Service | Глобальна обробка помилок через Gateway (§3.2)<br>зрозумілі повідомлення про відсутність результатів | Юзабіліті-тестування |
| MAINT-001 | Покриття парсингу ≥70%, CI ≤5 хв | Job Parser Service<br>Job Ingestion & Normalization Service | Модульні тести Parser+Ingestion<br>CI-гейт | Звіт покриття<br>Метрика CI |
| REL-003 | LLM down → повідомлення ≤30с + звичайний пошук | UI Components<br>HTTP Gateway Service<br>AI Consultant Service | Таймаут/детекція в AI Consultant<br>ізоляція модульними межами (§1, §3.3.5) | Хаос-експеримент |
| FUNC-001 | 0 вигаданих вакансій/посилань у відповіді ШІ | AI Consultant Service<br>Storage Service | Видача вакансій тільки через Storage<br>без AI→DB (§3.3.5) | Інтеграційний тест |

## Сценарії атрибутів якості

### Сценарій 1: Каталог під навантаженням (PERF-001)

Коли 100 шукачів одночасно фільтрують каталог з 10 000 вакансій, ланцюг Storage → Cache → DB видає сторінки по 20 вакансій, p95 часу відображення < 1 с.

**Тактики**: 
  - кешування Cache-Aside з TTL (§3.3.2); 
  - In-Memory зберігання часто запитуваних списків і результатів фільтрації (§3.3.2); 
  - інвалідація при надходженні нових вакансій (§3.4.2); 
  - обмеження обсягу відповіді пагінацією (§3.3.3).

### Сценарій 2: Недоступне джерело вакансій (REL-001)

Коли одне джерело не відповідає під час планового збору, Parser збирає решту, а каталог показує кеш віком ≤ 12 год з міткою часу останнього оновлення — без видимих користувачу помилок.

**Тактики**: 
  - ізольований фоновий збір поза запитами — BackgroundService (§3.4.1); 
  - виявлення недоступності та ізоляція відмов за джерелами (§3.4.1); 
  - поступова деградація — застарілий кеш з міткою часу (§3.3.2).

## Використання ШІ та внесок

| Об'єкт | Внесок | ШІ | Як перевірено |
|--------|--------|----|---------------|
| Матриця та сценарії | Дмитро | структурування, мапінг, посилання на рішення | самоперевірка автором, перевірка відносно `high-level-design.md` |
| Рядки FR-014…FR-016 (auth, адреса профілю, геокеш) | Дмитро | мапінг вимог на компоненти й проєктні рішення | самоперевірка автора; звірка з контролерами `AuthController`, `ProfileController`, `GeoController` і відповідними сервісами |
