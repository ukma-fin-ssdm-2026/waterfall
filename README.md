# Waterfall

[![CI](https://github.com/ukma-fin-ssdm-2026/waterfall/actions/workflows/ci.yml/badge.svg)](https://github.com/ukma-fin-ssdm-2026/waterfall/actions/workflows/ci.yml)

Цей проєкт - парсер сайтів для пошуку вакансій. Метою додатку є спрощення знаходження роботи за допомогою агрегації різних ресурсів, зручного пошуку між ними, та ШІ-агента; також зручна аналітика для роботодавців.

## Основні можливості

* **Агрегація вакансій із 4 платформ** — автоматизований фоновий збір (`JobParserService`) і пошук на запит користувача для **DOU**, **Work.ua**, **Djinni** та **Robota.ua** з уніфікованою нормалізацією полів (`categoryGroup`, `workFormat`, `experienceMonths`, валюта, навички).
* **Одночасний мультисайтовий парсинг** — вибір довільної комбінації з 1–4 сайтів (прапорці увімкнення/вимкнення для кожного сайту), індивідуальні налаштування фільтрів та сторінок для кожного ресурсу і паралельний запуск через `POST /api/v1/site-searches/batch` із прогресом по кожному сайту.
* **Повна база вакансій («База вакансій»)** — окрема вкладка для роботи з усіма накопиченими вакансіями одразу з 4 сайтів: мультивибір джерел із лічильниками, пошук із затримкою, фільтрація за канонічними й детальними категоріями, форматом роботи, досвідом, крос-валютною зарплатою (`USD`/`UAH`/`EUR`), свіжістю, компанією, локацією, стеком, вайт- і бан-листами, 13 варіантів сортування, а також експорт/імпорт JSON.
* **Офлайн-режим і синхронізація БД** — локальна база SQLite на клієнті (`ClientWaterfallDbContext`) зберігає зібрані офлайн вакансії (прямий збір DOU/Djinni через `OfflineSiteCollector`) та геокеш; є явний перемикач офлайн-режиму в «Системних налаштуваннях» і налаштовувана адреса API-сервера без перезапуску. В онлайн-режимі клієнт завантажує оновлення з сервера (`POST /api/v1/vacancies/sync`, `POST /api/v1/geo/sync`); прийом неперевірених вакансій клієнта у спільну серверну базу вимкнено за замовчуванням (`VacancySync:AcceptClientVacancies = false`).
* **Офлайн-перше «Обране» (FR-019)** — вкладка читає лише локальну SQLite і працює без сервера, включно з гостьовим режимом (збереження гостя переносяться на акаунт при вході); зміни синхронізуються у фоні, локальні наміри перемагають серверні, ліміт — 500 збережень, сторінка показує одну нотифікацію про несинхронізоване. Офлайн-матриця: збір — DOU/Djinni (Work.ua/Robota.ua блокуються Cloudflare без headless-браузера); збереження/нотатки/експорт — усі 4 сайти.
* **Персоналізовані рекомендації та особиста статистика** — підбір релевантних вакансій на основі збережених і переглянутих пропозицій (`GET /api/v1/vacancies/recommendations`), розрахунок дорожньої відстані до офісу та статистика активності шукача (`GET /api/v1/profile/stats`). Відстань на картці показується лише для вакансій із точною адресою офісу у місті користувача.
* **Ринкова аналітика** — агрегована статистика для ролі «Аналітик» (`GET /api/v1/analytics`): середні зарплати за грейдами й технологіями, частки категорій і динаміка публікацій.
* **ШІ-консультант (SSE + офлайн BYOK)** — діалоговий помічник (`POST /api/v1/ai-consultant/messages`) із контекстом, потоковою видачею та аналізом вибраних вакансій (`POST /api/v1/ai-consultant/analyze`), а в офлайн-режимі — прямий OpenAI-сумісний BYOK-клієнт (`DirectOpenAiConsultantService`) із пошуком по локальній базі (`search_vacancies`), маскуванням email/телефонів (`SensitiveTextMasker`) та захистом від prompt-ін'єкцій у текстах вакансій (`UntrustedPromptText`).

---

## Стек технологій

* **Backend**: C# (.NET 10, ASP.NET Core Web API), Swashbuckle / OpenAPI 3.0 (Code-First)
* **Frontend**: .NET MAUI (C#, XAML, CommunityToolkit.Mvvm), TypeScript (MCP-сервер)
* **Парсинг**: `HttpClient` + `XmlReader` + `HtmlAgilityPack` (DOU, Djinni) та headless Chromium через `PuppeteerSharp` (Work.ua, Robota.ua)
* **База даних та кешування**: Entity Framework Core — Microsoft SQL Server (продакшн), SQLite (локальний сервер і клієнтська офлайн-БД), `IMemoryCache` (Cache-Aside + Stale-Cache)
* **ШІ-інтеграція**: `Microsoft.Extensions.AI` (`OpenRouter`, `OpenAI`, `Anthropic` із ланцюжком резервування)
* **CI/CD & Інструменти**: GitHub Actions (7 наборів xUnit, Quality Gate ≥ 75% покриття, SonarCloud, SecurityCodeScan, gitleaks)

---

## Команда проєкту

| Учасник | Роль у команді | GitHub | Контакт (НаУКМА) |
| :--- | :--- | :--- | :--- |
| **Саєнко Данило** | Repo Maintainer | [@Danylo202](https://github.com/Danylo202) | [d.saienko@ukma.edu.ua](mailto:d.saienko@ukma.edu.ua) |
| **Мельник Дмитро** | CI Maintainer | [@deffin05](https://github.com/deffin05) | [dm.melnyk@ukma.edu.ua](mailto:dm.melnyk@ukma.edu.ua) |
| **Садиков Константін** | Documentation & Project Brief Lead | [@int3rrobang](https://github.com/int3rrobang) | [k.sadykov@ukma.edu.ua](mailto:k.sadykov@ukma.edu.ua) |
| **Сидоренко Денис** | Issue Tracker Lead | [@s1ngleo](https://github.com/s1ngleo) | [d.sydorenko@ukma.edu.ua](mailto:d.sydorenko@ukma.edu.ua) |

---

## Документація

* [**TeamCharter.md**](./TeamCharter.md) — командний статут (ролі, принципи комунікації, Git-процеси, етика та політика використання ШІ)
* [**Project-Description.md**](./Project-Description.md) — детальний опис проєкту, рамки розробки (Scope), припущення та Міні-ТЗ

### Артефакти вимог
* [**requirements.md**](./docs/requirements/requirements.md) — функціональні та нефункціональні вимоги (FR, NFR)
* [**user-stories.md**](./docs/requirements/user-stories.md) — користувацькі історії з критеріями прийнятності
* [**rtm.md**](./docs/requirements/rtm.md) — матриця простежуваності вимог (Requirements Traceability Matrix)

### Архітектура
* [**high-level-design.md**](./docs/architecture/high-level-design.md) — стиль, компоненти, розгортання, послідовність
* [**traceability-matrix.md**](./docs/architecture/traceability-matrix.md) — простежуваність вимог
* [**data-model.md**](./docs/architecture/data-model.md) — модель даних
* [**threat-model.md**](./docs/architecture/threat-model.md) — STRIDE (загрози)
* [**decisions/**](./docs/architecture/decisions/) — ADR-001…004
* [**uml/**](./docs/architecture/uml/) — `.puml` + `.svg`

### Проєктування та специфікація API (Лаб 4)
* [**api-design.md**](./docs/api/api-design.md) — документ проєктування REST API (ресурсна модель, ендпоінти, пагінація, обробка помилок)
* [**quality-attributes.md**](./docs/api/quality-attributes.md) — атрибути якості API
* [**openapi-generated.yaml**](./docs/api/openapi-generated.yaml) — згенерована специфікація OpenAPI 3.0 (100% Code-First, 0 рядків вручну; не редагувати)
* [**Swagger UI (інтерактивна документація)**](./docs/api/index.html) — автономний Swagger UI (CDN) поверх `openapi-generated.yaml`
* [**Код бекенду Web API**](./src/api/) — реалізація на C# (.NET 10 / ASP.NET Core)

#### API: запуск, Swagger UI та регенерація специфікації
1. Запуск API (див. ### Запуск нижче): `dotnet run --project src/api` — слухає `http://localhost:3000` (див. `src/api/Properties/launchSettings.json`).
2. Жива документація: `http://localhost:3000/api-docs` (Swagger UI), корінь `/` редіректить туди ж.
3. Статична документація без бекенда: `npx serve docs/api` → відкрити надрукований URL + `/index.html` (та сама сторінка, що й на GitHub Pages).
4. Онлайн на GitHub Pages: https://ukma-fin-ssdm-2026.github.io/waterfall/ — збірка через `.github/workflows/api-docs.yml`.
5. Регенерація специфікації з коду (Code-First): `dotnet run --project src/api -- --generate-openapi-and-exit` (або просто запуск сервера) — перезаписує `docs/api/openapi-generated.yaml` лише за наявності змін.
6. Перевірка повноти схеми: усі операції мають summary/description, усі моделі — описи та приклади, усі `$ref` вказують на визначені схеми, помилки — через `ApiErrorResponse`.

### Клієнт і якість коду (Лаб 5)
* [**progress.md**](./docs/code-quality/progress.md) — структура модулів, стан коду, запуск застосунку, результати перевірок якості
* [**static-analysis.md**](./docs/code-quality/static-analysis.md) — статичний аналіз безпеки
* [**review-report.md**](./docs/code-quality/review-report.md) — огляд коду команди [pun-intended-team](https://github.com/ukma-fin-ssdm-2026/pun-intended-team)
* [**TeamCharter.md §9**](./TeamCharter.md#9-політика-якості-та-огляду-коду) — стандарти коду, лінтери, чекліст Peer Review, Definition of Done
* Перед комітом: `dotnet format waterfall.slnx --verify-no-changes`; хук `gitleaks` — `pre-commit install` (див. [`.pre-commit-config.yaml`](./.pre-commit-config.yaml))

### Тестування та налагодження (Лаб 6)
* [**testing-strategy.md**](./docs/testing/testing-strategy.md) — стратегія тестування
* [**debugging-log.md**](./docs/testing/debugging-log.md) — журнал налагодження
* [**Звіт покриття**](./coverage-report/index.html) — звіт про покриття проекту тестами
* [**tests**](./tests/) — директорія тестів

### Планування тестування та огляди (Лаб 7)
* [**test-plan.md**](./docs/validation/test-plan.md) — план тестування
* [**review-log.md**](./docs/validation/review-log.md) — журнал оглядів

### Рефакторинг та управління релізами (Лаб 8)
* [**sonarcloud-report.md**](./docs/refactoring/sonarcloud-report.md) — Звіт SonarQube Cloud та результати рефакторингу
* [**CHANGELOG.md**](./CHANGELOG.md) — історія змін проєкту

### Надійність та збір даних (Лаб 9)
* [**reliability-report.md**](./docs/reliability/reliability-report.md) — звіт надійності (Scavenger Hunt, патерни стійкості, Health Checks `/health` та `/health/live`)
* [**data/raw/README.md**](./data/raw/README.md) — документація фонового парсингу, пошуку на сайтах (1–4 сайти) та офлайн-дампів

### Навігація застосунку .NET MAUI
Навігаційна оболонка обирається за платформою:
* **`DesktopHostPage`** (Windows) — лівий рейл із ролезалежними пунктами: Каталог, База вакансій, Рекомендації, ШІ-чат і Обране; внизу — Профіль і Налаштування. Для ролі «Аналітик» додається «Аналітика», а іншим вона показана замкненою.
* **`PhoneHostPage`** (телефон) — нижній бар із 5 розділів: Вакансії, Підбірка (для ролі «Аналітик» — Аналітика), ШІ-чат, Обране, Кабінет. «Вакансії» об'єднує Каталог і Базу вакансій, а «Кабінет» — Профіль, Налаштування та Підбірку/Аналітику через `PhoneSectionHostPage`; на Android розділи перемикаються нативним горизонтальним свайп-пейджером `SectionPagerView`.

Сторінки всередині розділів: **Каталог** — пошук на сайтах (один або 2–4 сайти одночасно з індивідуальними налаштуваннями) та локальна фільтрація результатів; **База вакансій** — повний список усіх вакансій (онлайн із сервера або локальна SQLite офлайн), максимальна крос-сайтова фільтрація по 4 сайтах, сортування, ручна синхронізація та експорт/імпорт JSON; **Обране** — збережені вакансії користувача; **Підбірка** — персоналізована добірка на основі вподобань та історії переглядів; **Аналітика** — ринкова аналітика зарплат, технологій та динаміки (роль «Аналітик»); **ШІ-чат** — чат із ШІ-асистентом та аналіз конкретних вакансій; **Профіль і Налаштування** — автентифікація JWT, адреса користувача для розрахунку відстані, особиста статистика, керування фоновим збором, налаштування парсерів і статус двосторонньої синхронізації локальної БД.

---

## Статус та запуск проєкту

### Запуск

#### Необхідно
* **.NET SDK 10.**
* **MAUI workload** (для UI): `dotnet workload install maui` (або `dotnet workload restore` у корені репозиторію).
* **Node.js та npm** (тільки для MCP-сервера, див. нижче).

#### Крок 0a. Секрети - JWT ключ
API вимагає ключі `Jwt:Key`, а також 'Security:EncryptionKey' (обидва мінімум 32 символи). Вони живуть **лише** у змінних середовища `Jwt__Key`/`Security__EncryptionKey` або у .NET User Secrets. Без ключа сервер падає на старті з `InvalidOperationException`; регенерація docs (`--generate-openapi-and-exit`) перевірку пропускає.

Генерація надійного ключа (≥256 біт; свіжий на кожне середовище):
```bash
# Linux/macOS:
openssl rand -base64 32
```
```powershell
# Windows PowerShell (.NET, без openssl):
[Convert]::ToBase64String((1..32 | ForEach-Object { Get-Random -Maximum 256 }))
```
```bash
# Кросплатформно через Python:
python3 -c "import secrets; print(secrets.token_urlsafe(32))"
```

Застосувати ключ — локальна розробка:
```bash
dotnet user-secrets set "Jwt:Key" "<вставити згенероване>" --project src/api
dotnet user-secrets set "Security:EncryptionKey" "<вставити згенероване>" --project src/api
```

Застосувати ключ — продакшн / CI:
```bash
# Linux/macOS:
export Jwt__Key="<вставити згенероване>"
export Security__EncryptionKey="<вставити згенероване>"
```
```powershell
# Windows PowerShell:
$env:Jwt__Key = "<вставити згенероване>"
$env:Security__EncryptionKey = "<вставити згенероване>"
```

#### Крок 0b. Секрети - LLM-ключі (необов'язково)
ШІ-функції вмикаються, щойно є ключ хоча б одного провайдера. Без ключів API запускається, а ШІ-запити отримують `503 LLM_UNAVAILABLE` і пропозицію звичайного пошуку (REL-003). Ключі не зберігаються в `appsettings.json` (THR-09): назви змінних задано в `Llm:Providers:<name>:ApiKeyEnv` (`OPENROUTER_API_KEY`, `OPENAI_API_KEY`, `ANTHROPIC_API_KEY`), а порядок провайдерів і моделі — у `Llm:Roles` (ADR-004).
- локальна розробка: `dotnet user-secrets set "Llm:Providers:openrouter:ApiKey" "<ключ>" --project src/api`
- середовище: `$env:OPENROUTER_API_KEY = "<ключ>"` (PowerShell) або `export OPENROUTER_API_KEY="<ключ>"` (Linux/macOS)
- для OpenRouter увімкніть zero data retention у налаштуваннях приватності акаунта (THR-06); ключі різних провайдерів дають резервні ланки ланцюжка
- живий димовий тест провайдерів (не запускається в CI): `$env:WATERFALL_LLM_LIVE = "1"` і `dotnet test tests/waterfall.Services.Tests --filter Llm`

#### Запуск API
```bash
dotnet restore src/api/Waterfall.Api.csproj
dotnet build src/api/Waterfall.Api.csproj
dotnet run --project src/api
```
API слухає `http://localhost:3000` (і `https://localhost:3001`); жива документація — `http://localhost:3000/api-docs` (Swagger UI).

Перший запуск створює `src/api/waterfall.db` із сід-даними. Тестові облікові записи:
* `seeker1@waterfall.com` / `DevSeeker1234`
* `123@123` / `123@123123@123`
* `analyst@waterfall.com` / `DevAnalyst1234`
* `admin@waterfall.com` / `DevAdmin12345` — адміністратор: лише вкладка «Системні налаштування» (фоновий збір, інтервал), без доступу до зміни вакансій

Усі тестові акаунти створюються лише в Development (`ASPNETCORE_ENVIRONMENT=Development`, як у `dotnet run`); на інших серверах їх немає. Зареєструватися з роллю адміністратора не можна.

#### Запуск Windows UI
За замовчуванням UI звертається до `http://localhost:3000`, але адресу API-сервера можна змінити без перезапуску в «Системних налаштуваннях» (підтримується HTTPS, наприклад Cloudflare Tunnel, а також явний офлайн-режим із локальною SQLite БД, прямим збором DOU/Djinni та BYOK ШІ-консультантом). В онлайн-режимі клієнт синхронізує локальну базу із сервером (завантаження нових вакансій клієнта на сервер увімкнене лише якщо на сервері виставлено `VacancySync:AcceptClientVacancies = true`).
```bash
dotnet run --project src/waterfall.UI -f net10.0-windows10.0.19041.0
```
Для збирання Windows UI потрібен встановлений MAUI workload: `dotnet workload install maui` (або `dotnet workload restore`).

#### Запуск Android UI
Потрібні Android SDK і емулятор або підключений пристрій з увімкненим USB-дебагом; MAUI workload із розділу вище вже покриває android-ціль.
```bash
dotnet build src/waterfall.UI/waterfall.UI.csproj -f net10.0-android
```
Запуск і деплой на пристрій або емулятор:
```bash
dotnet build src/waterfall.UI/waterfall.UI.csproj -f net10.0-android -t:Run
```
Емулятор за замовчуванням бачить API хоста як `http://10.0.2.2:3000` (логіка в `MauiProgram.cs`); на фізичному пристрої можна скористатися `adb reverse tcp:3000 tcp:3000` для `localhost:3000` або задати віддалений HTTPS-сервер (наприклад, Cloudflare Tunnel) у «Системних налаштуваннях» без перезбірки (cleartext `http://` на Android дозволено лише для `localhost` і `10.0.2.2`). На телефоні застосунок стартує в мобільному хості (`PhoneHostPage` + нативний секційний пейджер) — це очікувана поведінка, не окремий флейвор.

#### Тести та якість коду
```bash
dotnet test -f net10.0
```

**Генерація звіту покриття:**
```bash
# 1. Прогін всіх тестів зі збором покриття
dotnet test -c Release -f net10.0 --nologo --collect:"XPlat Code Coverage" --results-directory ./TestResults

# 2. Відновити інструменти та зібрати звіт (потрібен dotnet-reportgenerator-globaltool)
dotnet tool restore
dotnet tool run reportgenerator \
  -reports:"TestResults/**/coverage.cobertura.xml" \
  -targetdir:"coverage-report" \
  -reporttypes:"TextSummary;Html" \
  -assemblyfilters:"+waterfall.*;+Waterfall.*" \
  -classfilters:"-Microsoft.AspNetCore.OpenApi.Generated*;-*Program*"
```
Звіт доступний у `coverage-report/index.html` та `coverage-report/Summary.txt`.

Перевірка форматування (без `--verify-no-changes` для виправлення):
```bash
dotnet format waterfall.slnx --verify-no-changes
```

### MCP-сервер
TypeScript MCP-сервер в [`src/mcp/`](./src/mcp/), згенерований зі знімка специфікації OpenAPI (Лаб 4) — надає базовий набір інструментів каталогу/збережених вакансій (9 інструментів); актуальну повну специфікацію API завжди дивіться в [`openapi-generated.yaml`](./docs/api/openapi-generated.yaml).

**Запуск:**
1. Запустіть API: `dotnet run --project src/api` (має слухати `http://localhost:3000`).
2. Встановіть залежності MCP-сервера: `cd src/mcp && npm install`.
3. Запустіть: `npm run build` (`API_BASE_URL=http://localhost:3000` за замовчуванням;
   за потреби скопіюйте `.env.example` у `.env` і змініть `API_BASE_URL` та `PORT`).

**Підключення до агента:**
* *Claude Code* — додайте локальний stdio-сервер:
  `claude mcp add --scope project --transport stdio waterfall -- npm --prefix src/mcp start`.
* *OpenCode* — додайте у конфіг у розділ `mcp` наступний блок:
```json
"waterfall": {
   "type": "local",
   "command": [ "npm", "start" ],
   "cwd": "src/mcp",
   "enabled": true
}
```


## Використання ШІ та внесок

| Об'єкт | Внесок | ШІ | Як перевірено |
|--------|--------|----|---------------|
| весь документ | Денис — початкова версія, редагування | так (коміт a0ba4d6) | обговорено командою на дзвінку; перевірено викладачем (issue #10, README 5/5) |
| посилання на артефакти вимог | Денис | так, додавання посилань | самоперевірка автора (§8) |
| розділ `### Архітектура` (навігація) | Садиков Константін | структурування посилань | самоперевірка автора (§8); рев'ю в PR |
| розділ `### MCP-сервер` | Дмитро | структурування інструкцій | самоперевірка автора (§8) |
| крок `0b` (налаштування LLM-ключів) | Садиков Константін | формулювання за ADR-004 і `Llm`-конфігурацією | самоперевірка автора (§8); запуск API без ключів |
| розділ `#### API: запуск, Swagger UI та регенерація специфікації` | Константін | текст інструкцій | самоперевірка автора (§8): скрипт `$ref`/описів/прикладів, HEAD-перевірка CDN, рев'ю в PR |
| розділ `### Клієнт і якість коду (Лаб 5)` | Садиков Константін | так, текст | самоперевірка автора (§8); команди запущено локально |
| примітка про секрети JWT, п. 2 (§ Запуск) | Дмитро (запит) + ШІ-агент (текст) | так | перевірено запуском: fail-fast без `Jwt__Key`, успішний старт і регенерація з ключем |
| розділ `### Запуск` | Дмитро | так | самоперевірка автора (§8); команди перевірено локально |

