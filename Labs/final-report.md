# Фінальний звіт проєкту Waterfall

**Курс:** Методи розробки програмних систем (НаУКМА, Факультет інформатики, осінь 2026)  
**Команда:** `waterfall`  
**Репозиторій:** [ukma-fin-ssdm-2026/waterfall](https://github.com/ukma-fin-ssdm-2026/waterfall)  
**Документація API (GitHub Pages):** https://ukma-fin-ssdm-2026.github.io/waterfall/  
**Дата фіналізації:** грудень 2026  

---

## 1. Огляд проєкту та його еволюція

**Waterfall** — кросплатформний агрегатор IT та не-IT вакансій із чотирьох українських платформ (**DOU**, **Djinni**, **Work.ua**, **Robota.ua**) із єдиною моделлю нормалізації, офлайн-режимом та двосторонньою синхронізацією локальної БД, розрахунком відстані до офісу, персоналізованими рекомендаціями, ринковою аналітикою та діалоговим ШІ-консультантом.

### Стек технологій
* **Backend:** C# (.NET 10, ASP.NET Core Web API), Swashbuckle / OpenAPI 3.0 (Code-First)
* **Frontend:** .NET MAUI (Windows + Android, CommunityToolkit.Mvvm), клієнтська бібліотека `waterfall.Client` (`net10.0`)
* **Парсинг:** `HttpClient` + `XmlReader` + `HtmlAgilityPack` (DOU, Djinni) та headless Chromium через `PuppeteerSharp` (Work.ua, Robota.ua)
* **Дані та кеш:** Entity Framework Core (SQLite для локального сервера й офлайн-клієнта, MSSQL для продакшну), `IMemoryCache` (Cache-Aside + Stale-Cache)
* **ШІ та інтеграції:** `Microsoft.Extensions.AI` (`OpenRouter`, `OpenAI`, `Anthropic` з ланцюжком fallback), TypeScript MCP-сервер (`src/mcp`)
* **CI/CD та якість:** GitHub Actions (self-hosted Linux), 7 наборів xUnit, ReportGenerator (Quality Gate ≥ 75% покриття), SonarQube Cloud, SecurityCodeScan, `gitleaks`

### Еволюція проєкту протягом семестру
1. **Лаб 1–4 (вересень – початок жовтня): фундамент і проєктування.** Налаштовано командний статут, процеси GitHub Flow, вимоги (`US-001`–`US-013`, FR, ISO 25010 NFR, RTM), високорівневу архітектуру (UML-діаграми, STRIDE, `ADR-001`–`ADR-003`), Code-First OpenAPI 3.0 специфікацію, GitHub Pages Swagger UI та MCP-сервер.
2. **Лаб 5–8 (жовтень – мідтерм 02.11): конструювання, тестування та рефакторинг.** Побудовано клієнтський шар і початкові вкладки MAUI, впроваджено стандарти коду (`.editorconfig`, `SecurityCodeScan`, `gitleaks`), TDD + FsCheck property-based тести, план тестування та огляд ШІ-коду, проведено рефакторинг за SonarQube Cloud (реліз `v0.1.1`) і реалізовано вертикальний зріз ШІ-консультанта з `ADR-004`, SSE-стрімінгом та нормалізацією вакансій.
3. **Лаб 9–10 та фінальна фаза (листопад – грудень): надійність, мультисайт, редизайн і масштабування.** Додано парсер Robota.ua й headless Chromium (`PuppeteerSharp`), усунено 4 критичні проблеми надійності + додано `/health` і `/health/live`, проаналізовано метрики DORA, реалізовано мультисайтовий batch-пошук і двосторонню SQLite-синхронізацію («База вакансій»), виконано повний редизайн MAUI UI (окремі хости `DesktopHostPage` / `PhoneHostPage`, нативний Android-пейджер, пагінація, ролева навігація, стани переглянутості), перехід на EF Core Migrations та оптимізацію CI/Sonar на self-hosted раннерах.

---

## 2. Покриття етапів курсу та мапа артефактів

### 2.1. Вимоги та проєктування
* **Вимоги:** 13 користувацьких історій (`US-001`–`US-013`), 19 функціональних вимог (`FR-*`), 9 нефункціональних вимог за ISO 25010 (`PERF`, `SEC`, `REL`, `USE`, `MAINT`) та матриця простежуваності:
  * [docs/requirements/user-stories.md](../docs/requirements/user-stories.md)
  * [docs/requirements/requirements.md](../docs/requirements/requirements.md)
  * [docs/requirements/rtm.md](../docs/requirements/rtm.md)
* **Архітектура та безпека:** модульний моноліт (`API → Services → Repository`, окремий клієнт `UI → Client`), 4 PlantUML-діаграми (з рендером SVG), 4 архітектурні рішення (`ADR-001`–`ADR-004`) і модель загроз STRIDE (`THR-01`–`THR-14`):
  * [docs/architecture/high-level-design.md](../docs/architecture/high-level-design.md)
  * [docs/architecture/data-model.md](../docs/architecture/data-model.md)
  * [docs/architecture/threat-model.md](../docs/architecture/threat-model.md)
  * [docs/architecture/traceability-matrix.md](../docs/architecture/traceability-matrix.md)
  * [docs/architecture/decisions/](../docs/architecture/decisions/README.md) · [docs/architecture/uml/](../docs/architecture/uml/)
* **API:** 100% Code-First OpenAPI 3.0 із автогенерацією та інтерактивним Swagger UI:
  * [docs/api/api-design.md](../docs/api/api-design.md) · [docs/api/quality-attributes.md](../docs/api/quality-attributes.md)
  * [docs/api/openapi-generated.yaml](../docs/api/openapi-generated.yaml) · [docs/api/index.html](../docs/api/index.html)

### 2.2. Реалізація, якість коду та рефакторинг
* **Стандарти та SAST:** єдиний `.editorconfig` + `dotnet format --verify-no-changes`, аналізатор `SecurityCodeScan.VS2019` (`5.6.7`), хук `gitleaks` ([.pre-commit-config.yaml](../.pre-commit-config.yaml)) та політика огляду коду в [TeamCharter.md §9](../TeamCharter.md#9-політика-якості-та-огляду-коду).
  * Під час аудиту SAST ([docs/code-quality/static-analysis.md](../docs/code-quality/static-analysis.md)) виявлено та усунено вразливість **CWE-532** (логування email користувачів у `AuthController` і `AuthenticationService`, коміт `e6ede5d`) із додаванням регресійних тестів.
  * Огляд стороннього репозиторію: [docs/code-quality/review-report.md](../docs/code-quality/review-report.md).
  * Поточний стан модулів: [docs/code-quality/progress.md](../docs/code-quality/progress.md).
* **Рефакторинг (SonarQube Cloud) та версіонування:**
  * Детальний звіт До/Після: [docs/refactoring/sonarcloud-report.md](../docs/refactoring/sonarcloud-report.md).
  * Ключові покращення: усунуто 11 ReDoS-вразливостей `S6444` (`[GeneratedRegex]` із таймаутом 1000 мс, вразливості **15 → 4**), вилучено дублювання гео-логіки (`GeoAddressHelper`) і HTML-парсерів (`Html.cs`, дублювання **18,5% → 3,6%** після виключення згенерованого `coverage-report/`), знижено когнітивну складність `SiteCrawler.CrawlAsync` (**35 → 9**) і `VacancyIngestionService.ParseSalary` (**17 → 8**) із попередніми характеризаційними тестами; SonarQube Quality Gate зроблено обов'язковою перевіркою PR.
  * Після мідтерму додатково проведено міграцію схеми БД із сирого DDL на **EF Core Migrations** + `user_version` на клієнті, відновлено композитний ключ/FK `SavedVacancies`, додано індекси `Vacancies` замість повного сканування таблиць та усунуто дублювання пагінації (`PagedVacancyListViewModel`) і вибору вакансій (`VacancySelectionCoordinator`).
  * Історія змін та SemVer: [CHANGELOG.md](../CHANGELOG.md) (теги `v0.1.1`, фінальний реліз `v1.0.0` готується після злиття останніх PR).

### 2.3. Тестування, валідація та надійність
* **Автоматизоване тестування (7 наборів xUnit):**
  * `waterfall.Ingestion.Tests`, `waterfall.Client.Tests` (включно з FsCheck property-based тестом декодування JWT), `waterfall.Auth.Tests`, `waterfall.Repository.Tests` (зокрема тести `PERF-001` і `SEC-001`), `waterfall.Services.Tests`, `waterfall.Api.Tests`, `waterfall.Reliability.Tests`.
  * **Загалом:** актуальну кількість тестів по всіх 7 наборах і зведене покриття (при обов'язковому CI Quality Gate **≥ 75%**) зафіксовано в єдиному першоджерелі — [docs/testing/testing-strategy.md §1](../docs/testing/testing-strategy.md#1-поточний-статус-єдине-першоджерело-метрик) та [coverage-report/Summary.txt](../coverage-report/Summary.txt) (0 падінь; +1 опціональний live LLM smoke-тест).
  * Артефакти: [docs/testing/testing-strategy.md](../docs/testing/testing-strategy.md), [docs/testing/debugging-log.md](../docs/testing/debugging-log.md) (3 кейси «Зламай, потім відлагодь»), [coverage-report/index.html](../coverage-report/index.html).
* **Валідація та огляди ШІ-коду:** [docs/validation/test-plan.md](../docs/validation/test-plan.md), [docs/validation/review-log.md](../docs/validation/review-log.md) (детальний чекліст-аудит ШІ-коду PR #104 і PR #114).
* **Інженерія надійності:** виявлено 8 проблем надійності (`FIND-01`–`FIND-08`), виправлено 4 пріоритетні (`FIND-01` стійкий `robots.txt` із backoff, `FIND-05` валідація координат і ліміт пакета 500, `FIND-06` guard clauses у `SavedVacancyService`, `FIND-07` типізований `catch (JsonException)` із логуванням), додано ендпоінти `/health` і `/health/live` із 8 тестами ін'єкції збоїв: [docs/reliability/reliability-report.md](../docs/reliability/reliability-report.md).

### 2.4. CI/CD та метрики DORA
* **Аналіз DORA:** 32 запуски CI на `main` — частота розгортань **8,1/тиждень**, медіанний lead time **30,9 год** (96% часу припадає на рев'ю PR), частота збоїв **15,6%**, медіанний час відновлення **50 хв**: [docs/ci-cd/dora-summary.md](../docs/ci-cd/dora-summary.md), [docs/ci-cd/metrics-raw.md](../docs/ci-cd/metrics-raw.md).
* **Реалізовані покращення конвеєра:**
  1. PR #180: об'єднано `build` і `test` в один job (один слот черги на спільних раннерах) і додано пропуск збірки/тестів для PR лише з документацією (`docs_only`, прогін за 11 с).
  2. PR #243: оптимізовано роботу на self-hosted Linux-раннерах — створено [`waterfall.ci.slnx`](../waterfall.ci.slnx) для паралельного запуску тестів з обмеженням потоків (`-m:2`, `RunConfiguration.MaxCpuCount=2`), вимкнено дублюючі аналізатори в `ci.yml`, додано повторне використання встановленого `.NET 10.0.403` та глобальних утиліт, `concurrency: cancel-in-progress: true`, і виправлено гонку блокувань SQLite у `SiteSearchServiceTests`. Виміряний ефект на базі 1 101 тесту: **`CI / test` 03:41 → 01:54 (−48%)**, **`SonarQube Cloud` 06:40 → 03:07 (−53%)**.

---

## 3. Командна робота та індивідуальний внесок

| Учасник | Основна роль ([TeamCharter.md](../TeamCharter.md)) | Ключовий внесок у фінальну систему | Рефлексія / Відео |
| :--- | :--- | :--- | :--- |
| **Сидоренко Денис** (`@s1ngleo`) | Issue Tracker Lead / Requirements Lead | Координація команди та інтеграції, вимоги (`FR`), мультисайтовий batch-пошук (`POST /site-searches/batch`), вкладка «База вакансій», локальна SQLite та синхронізація, геосервіс, рекомендації, рефакторинг гео-дублювання й ReDoS (`v0.1.1`), надійність (`FIND-01/05/06/07`, `/health`, fault-injection тести) | [reflection_denys.md](./reflection_denys.md) |
| **Садиков Константін** (`@int3rrobang`) | Documentation Lead / Client & AI Architecture | Політика якості й формат розкриття ШІ (`TeamCharter §8/§9`), `ADR-001`–`ADR-004`, Swagger UI (Pages), клієнт `waterfall.Client` і MAUI-редизайн (`DesktopHostPage`/`PhoneHostPage`, Android-пейджер, пагінація, ролева навігація, стани переглянутості), налаштовувана адреса API, офлайн-режим і ШІ-консультант (SSE, `FallbackChatClient`, BYOK, аналіз вакансій), TDD/FsCheck, EF Migrations та індексація БД, оптимізація CI/Sonar (PR #243) | [reflection_konstantin_sadykov.md](./reflection_konstantin_sadykov.md) · *(відео додається до дедлайну)* |
| **Саєнко Данило** (`@Danylo202`) | Repo Maintainer / QA & Ingestion Lead | Нефункціональні вимоги (ISO 25010), модель загроз STRIDE, парсери DOU/Djinni/Work.ua/Robota.ua, headless browser fetcher (`PuppeteerSharp`), runtime-перемикач парсера, захист від prompt-ін'єкцій ШІ (`UntrustedPromptText`), аналіз SonarQube та рефакторинг модуля збору (`Html.cs`, `SiteCrawler`, `ParseSalary`), розрахунок метрик DORA та план покращень | *(посилання оновлюється після коміту учасника)* |
| **Мельник Дмитро** (`@deffin05`) | CI Maintainer / Traceability & Backend Lead | CI/CD workflows і branch rulesets, автентифікація JWT та ролі, RTM, MCP-сервер (`src/mcp`), особиста статистика (`FR-007`), вимірювання бонусу DORA (PR #180), закриття функціональних прогалин аналітики, нотаток, кешу та експорту/імпорту | [reflection_dmytro_melnyk.md](./reflection_dmytro_melnyk.md) |

> *Примітка:* перед фінальним дедлайном (08.12.2026 23:59) оновлюються посилання на решту рефлексій `Labs/reflection_*.md` та фінальний знімок тестів/покриття у [`docs/testing/testing-strategy.md`](../docs/testing/testing-strategy.md).

---

## 4. Запуск та демонстрація системи

Детальні інструкції наведено в [README.md § Статус та запуск проєкту](../README.md#статус-та-запуск-проєкту). Короткий сценарій локального демо:

1. **Налаштування секретів (одноразово):**
   ```bash
   dotnet user-secrets set "Jwt:Key" "<випадковий-ключ-32+-символи>" --project src/api
   # Обов'язковий 32-байтовий ключ шифрування ПД (base64, SEC-001):
   dotnet user-secrets set "Security:EncryptionKey" "<32-байти-у-base64>" --project src/api
   # За бажанням для живого ШІ-консультанта (без ключа спрацьовує 503 REL-003 fallback):
   dotnet user-secrets set "Llm:Providers:openrouter:ApiKey" "<ключ>" --project src/api
   ```
2. **Запуск API (`http://localhost:3000`, Swagger UI — `/api-docs`, Health — `/health`):**
   ```bash
   dotnet run --project src/api
   ```
   У режимі `Development` автоматично створюється `src/api/waterfall.db` з тестовими обліковими записами для демо (створюються лише в `Development`, на інших серверах їх немає; повний список — у [README.md, розділ «Запуск API»](../README.md#запуск-api)):
   * `seeker1@waterfall.com` / `DevSeeker1234` — шукач
   * `analyst@waterfall.com` / `DevAnalyst1234` — аналітик
   * `admin@waterfall.com` / `DevAdmin12345` — адміністратор
3. **Запуск клієнта MAUI:**
   ```bash
   # Windows:
   dotnet run --project src/waterfall.UI -f net10.0-windows10.0.19041.0
   # Android (емулятор бачить API на 10.0.2.2:3000; фізичний пристрій — через adb reverse tcp:3000 tcp:3000):
   dotnet build src/waterfall.UI/waterfall.UI.csproj -f net10.0-android -t:Run
   ```
4. **Перевірка тестів та форматування:**
   ```bash
   dotnet test waterfall.ci.slnx -c Release
   dotnet format waterfall.slnx --verify-no-changes
   ```

---

## 5. Етика, конфіденційність, ліцензування та інклюзивність

* **Конфіденційність даних:**
  * Усі персональні дані користувачів (паролі, токени, збережені вакансії, історія переглядів) ізольовані за `user_id` із перевіреного JWT; паролі хешуються через `PasswordHasher`, токени на пристрої зберігаються в захищеному сховищі ОС (`SecureStorage`), а email-адреси виключено з серверних логів (CWE-532).
  * При зверненні до зовнішніх LLM-провайдерів (`THR-06`) на сервері та в офлайн/BYOK-клієнті вилучаються ідентифікатори акаунта, email-адреси та номери телефонів маскуються спільним класом `SensitiveTextMasker` перед відправленням на зовнішній API, тексти вакансій ізолюються через `UntrustedPromptText`, інтерфейс містить явне попередження не вводити приватні дані, у документації рекомендовано вмикати Zero Data Retention (OpenRouter), а система зберігає повну працездатність без LLM (`REL-003`).
  * Ендпоінти синхронізації (`/vacancies/sync`, `/geo/sync`) закриті авторизацією, прийом неперевірених вакансій від клієнта у спільну базу вимкнено за замовчуванням (`VacancySync:AcceptClientVacancies = false`).
* **Відповідальний збір даних:** фоновий парсер і пошук на запит по Djinni/DOU дотримуються `robots.txt` (включно з коректною паузою при `401`/`403`/`429`/`5xx` та обриві з'єднання), а для пошуку на запит по Work.ua/Robota.ua (які закривають `robots.txt` за Cloudflare) свідомо зберігаються паузи між запитами (≤ 2 запити/с), очищення HTML-описів від скриптів, перевірка належності URL до домену джерела (`THR-03`) і посилання на першоджерело вакансії.
* **Інклюзивність і доступність:** клієнт адаптований під настільні (Windows) та мобільні (Android) екрани з уніфікованою геометрією елементів взаємодії (мінімальна висота 44 px для зручного натискання), підтримує світлу, темну та AMOLED-теми, контрастні стани елементів керування та офлайн-роботу при нестабільному інтернет-з'єднанні.
* **Ліцензування:** проєкт поширюється під ліцензією MIT ([LICENSE](../LICENSE)); повний перелік і атрибуцію сторонніх залежностей, вбудованих шрифтів/іконок (`Lucide`, `Open Sans`), build-time аналізатора `SecurityCodeScan` (`PrivateAssets="all"`) та відкритих геоданих OpenStreetMap (ODbL 1.0) наведено в [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md).

---

## 6. Використання ШІ та внесок

| Об'єкт | Внесок | ШІ | Як перевірено |
| :--- | :--- | :--- | :--- |
| `Labs/final-report.md` (структура, зведення артефактів, метрик і внесків команди) | Садиков Константін | Збір метрик і посилань із репозиторію, чернетка тексту | Звірка кожного посилання, кількості тестів, метрик SonarQube/DORA/PR #243 та ролей із файлами у `docs/`, `TeamCharter.md`, `CHANGELOG.md` і `git log` |
