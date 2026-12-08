# Third-Party Licenses and Attributions

Waterfall is licensed under the [MIT License](./LICENSE). This project bundles and depends on the following third-party open-source software, fonts, and public data services.

## Bundled Fonts & Icons

| Asset | Path | License | Attribution |
| :--- | :--- | :--- | :--- |
| **Lucide Icons** | `src/waterfall.UI/Resources/Fonts/lucide.ttf` | ISC (portions MIT, Feather Icons) | Copyright (c) Lucide Contributors; portions Copyright (c) Cole Bemis (Feather) |
| **Open Sans** | `src/waterfall.UI/Resources/Fonts/OpenSans-*.ttf` | Apache-2.0 / SIL OFL 1.1 | Designed by Steve Matteson (Google Fonts / .NET MAUI template) |

## .NET NuGet Dependencies

| Package / Family | License | Usage |
| :--- | :--- | :--- |
| `Microsoft.AspNetCore.*`, `Microsoft.EntityFrameworkCore.*`, `Microsoft.Extensions.*`, `Microsoft.Maui.*`, `Microsoft.Data.Sqlite`, `System.Security.Cryptography.Pkcs` | MIT | Web API, EF Core, .NET MAUI UI, AI abstractions, configuration & logging |
| `CommunityToolkit.Mvvm` | MIT | MVVM source generators & messaging (`waterfall.Client`) |
| `OpenAI` | MIT | OpenAI / OpenRouter client SDK |
| `Anthropic` | MIT | Anthropic Claude client SDK |
| `Swashbuckle.AspNetCore`, `Swashbuckle.AspNetCore.Annotations` | MIT | Code-First OpenAPI 3.0 generation & Swagger UI |
| `HtmlAgilityPack` | MIT | HTML parsing for vacancy scrapers |
| `PuppeteerSharp`, `PuppeteerExtraSharp` | MIT | Headless Chromium browser fetching (`Work.ua`, `Robota.ua`) |
| `YamlDotNet` | MIT | YAML serialization for OpenAPI export |
| `SQLitePCLRaw.bundle_e_sqlite3` | Apache-2.0 | Native SQLite bindings |
| `Microsoft.Playwright` | Apache-2.0 | Browser automation support |
| `xunit`, `xunit.runner.visualstudio` | Apache-2.0 | Unit, integration & reliability test suites (test projects only) |
| `FsCheck.Xunit` | BSD-3-Clause | Property-based testing (test projects only) |
| `coverlet.collector`, `Microsoft.NET.Test.Sdk`, `Microsoft.Extensions.TimeProvider.Testing` | MIT | Test runner & code coverage collection (test projects only) |
| `SecurityCodeScan.VS2019` | LGPL-3.0-or-later | **Build-time Roslyn SAST analyzer only** (`PrivateAssets="all"`; not linked or redistributed in compiled binaries) |

## TypeScript / npm Dependencies (`src/mcp`)

| Package | License | Usage |
| :--- | :--- | :--- |
| `@modelcontextprotocol/sdk` | MIT | Model Context Protocol server runtime |
| `axios` | MIT | HTTP client for calling Waterfall API |
| `zod` | MIT | Runtime schema validation |
| `dotenv` | BSD-2-Clause | Environment variable loading |
| `typescript` | Apache-2.0 | Compiler (devDependency) |
| `eslint`, `@eslint/js`, `typescript-eslint`, `eslint-plugin-security`, `@types/node` | MIT | Linting & type definitions (devDependencies) |

## Web Documentation & External Public Services

* **Swagger UI** (loaded via CDN in `docs/api/index.html`) — Apache-2.0 License (SmartBear Software).
* **OpenStreetMap / Photon / OSRM** (used for address geocoding and commute distance estimation) — Map & geocoding data © [OpenStreetMap](https://www.openstreetmap.org/copyright) contributors, available under the **ODbL 1.0**; Photon (Apache-2.0, Komoot); OSRM (BSD-2-Clause).
* **Wikipedia API** (geocoding fallback) — Content available under **CC BY-SA 4.0**.
