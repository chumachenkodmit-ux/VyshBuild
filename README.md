# ВышBuild — проверка сдач домашних работ «на сборку»

> «Если зелёное — можно спать»

Домашнее задание №3 по курсу «Конструирование программного обеспечения»: микросервисная серверная часть
с синхронным межсервисным взаимодействием.

**Автор:** Чумаченко Дмитрий Олегович, БПИ257

Студент загружает работу (кто сдаёт, задание, файл). Система сохраняет файл, сразу синхронно прогоняет
эвристическую проверку «похоже ли это на собираемый проект» и сохраняет build report. Преподаватель
получает сводку по заданию: у кого зелёный билд, у кого красный и почему.

**Стек:** C# / ASP.NET Core 8, EF Core + SQLite (у каждого сервиса своя база), Swashbuckle (Swagger),
Docker Compose.

---

## Содержание

1. [Быстрый старт](#быстрый-старт)
2. [Архитектура и разделение ответственности](#архитектура-и-разделение-ответственности)
3. [API](#api)
4. [Сценарий сдачи end-to-end](#сценарий-сдачи-end-to-end)
5. [Что происходит, если Store или Analyze недоступен](#что-происходит-если-store-или-analyze-недоступен)
6. [Алгоритм «проверки на сборку»](#алгоритм-проверки-на-сборку)
7. [Хранение данных](#хранение-данных)
8. [Postman и Swagger](#postman-и-swagger)
9. [Структура репозитория](#структура-репозитория)

---

## Быстрый старт

Нужен только Docker (Docker Desktop на macOS/Windows).

```bash
docker compose up --build
```

После запуска:

| Что | Адрес |
|---|---|
| **API Gateway + Swagger UI** (единая точка входа) | http://localhost:8000/swagger |
| File Storing Service, Swagger (для отладки) | http://localhost:5001/swagger |
| File Analysis Service, Swagger (для отладки) | http://localhost:5002/swagger |

Проверить, что всё поднялось:

```bash
curl http://localhost:8000/api/health
```

Сдать работу и сразу получить отчёт:

```bash
curl -X POST http://localhost:8000/api/submissions \
  -F "studentName=Иванов Иван" \
  -F "assignmentId=hw3" \
  -F "file=@test-data/good-csharp.zip"
```

Сводка по заданию:

```bash
curl http://localhost:8000/api/assignments/hw3/reports
```

Полная демонстрация (нормальный сценарий + падение каждого сервиса): `./scripts/demo.sh`.

Автоматическая проверка всех сценариев без Docker (сборка, запуск сервисов, 47 проверок, включая падения
Store и Analyze): `bash scripts/check.command` — итог и подробности пишутся в `check-log.txt`.

Остановить и удалить данные: `docker compose down -v`.

### Запуск без Docker (для разработки)

```bash
dotnet run --project src/FileStoringService --urls http://localhost:5001
dotnet run --project src/FileAnalysisService --urls http://localhost:5002
dotnet run --project src/ApiGateway --urls http://localhost:8000
```

Адреса сервисов по умолчанию уже прописаны в `appsettings.json` под такой запуск. Проекты нацелены на .NET 8,
но благодаря `RollForward=Major` запускаются и на более новом runtime (например, .NET 10).

---

## Архитектура и разделение ответственности

```
                    ┌──────────────────────────────┐
  Клиент            │         API Gateway          │
  (студент,  ─────► │  :8000  /api/...             │
  преподаватель,    │  маршрутизация, оркестрация  │
  Postman, Swagger) │  «сохранить → проверить»,    │
                    │  обработка падений сервисов  │
                    └───────┬──────────────┬───────┘
                   HTTP/JSON│              │HTTP/JSON
                  (sync)    │              │(sync)
                            ▼              ▼
          ┌─────────────────────┐   ┌──────────────────────────┐
          │ File Storing Service│◄──│ File Analysis (Build)    │
          │ :5001               │   │ Service :5002            │
          │ файлы + метаданные  │   │ эвристика «на сборку»,   │
          │ сдачи               │   │ отчёты, сводки           │
          ├─────────────────────┤   ├──────────────────────────┤
          │ volume storing-data │   │ volume analysis-data     │
          │ files/*.bin         │   │ reports.db (SQLite)      │
          │ storage.db (SQLite) │   │                          │
          └─────────────────────┘   └──────────────────────────┘
```

### Как разрезаны ответственности Store / Analyze / Gateway

| Сервис | Отвечает за | Не делает |
|---|---|---|
| **File Storing Service** (Store) | Приём файла, сохранение на диск, учёт сдачи (кто, когда, по какому заданию, имя файла, размер, SHA-256), выдача метаданных и содержимого. `submissionId` = идентификатор сохранённого файла. | Ничего не знает о проверках и отчётах. |
| **File Analysis Service** (Analyze / Build Service) | Забирает файл из Store по `submissionId`, прогоняет эвристику «на сборку», хранит build report, отдаёт отчёты и сводку по заданию. | Не принимает файлы от клиентов и не хранит их. |
| **API Gateway** | Единственная точка входа для клиентов. Маршрутизирует запросы, оркестрирует сценарий «сохранить → проверить», склеивает данные двух сервисов (карточка сдачи, сводка с непроверенными сдачами), превращает любые сбои в понятные ответы. | Не хранит данных — у него нет базы. |

Почему так:

- **У каждого сервиса своя база** (два отдельных SQLite-файла в разных volume). Общей БД нет, сервисы
  общаются только по HTTP — это не «микросервисы ради галочки».
- **Метаданные сдачи живут в Store вместе с файлом.** Сдача — это «кто, когда, по какому заданию, ссылка
  на файл», то есть метаданные артефакта. Храня их рядом с файлом, мы исключаем ситуацию «файл есть, а
  записи о сдаче нет» и наоборот. Store при этом не содержит бизнес-логики — только хранение и выдачу.
- **Analyze сам забирает файл из Store** по `submissionId`, а не получает байты от gateway: gateway не
  гоняет файл дважды, а сервис анализа можно вызвать повторно для уже сохранённой сдачи.
- **Analyze хранит копию «кто/задание» в отчёте**, чтобы сводка по заданию строилась одним запросом к
  своей базе без N вызовов в Store.

---

## API

Клиенты ходят **только в gateway** (`http://localhost:8000`). Все ответы — JSON.

| Метод | Путь | Что делает |
|---|---|---|
| `POST` | `/api/submissions` | Сдать работу (multipart: `studentName`, `assignmentId`, `file`). Сохраняет файл и синхронно проверяет. **201** + сдача и build report. |
| `GET` | `/api/submissions?assignmentId=hw3` | Список сдач (опционально по заданию). |
| `GET` | `/api/submissions/{submissionId}` | Карточка сдачи: метаданные + отчёт (если анализ недоступен — метаданные всё равно вернутся, причина в `reportError`). |
| `GET` | `/api/submissions/{submissionId}/report` | Build report сдачи. |
| `POST` | `/api/submissions/{submissionId}/analyze` | Повторно проверить сохранённую сдачу (например, после падения анализа). |
| `GET` | `/api/submissions/{submissionId}/file` | Скачать исходный файл. |
| `GET` | `/api/assignments/{assignmentId}/reports` | **Сводка для преподавателя**: сколько зелёных/красных, `successRate`, список отчётов, сдачи без отчёта (`notAnalyzed`). |
| `GET` | `/api/reports/{reportId}` | Отчёт по идентификатору. |
| `GET` | `/api/health` | Кто из сервисов жив (200 — все, 503 — `degraded`). |

Внутренние API (для межсервисного взаимодействия и отладки):

| Сервис | Метод и путь | Что делает |
|---|---|---|
| Store | `POST /files` | Сохранить файл + метаданные (multipart). |
| Store | `GET /files?assignmentId=` | Список файлов. |
| Store | `GET /files/{id}` | Метаданные. |
| Store | `GET /files/{id}/content` | Содержимое. |
| Analyze | `POST /reports` `{ "submissionId": "..." }` | Проанализировать сдачу, сохранить отчёт (201 — новый, 200 — пересчитан). |
| Analyze | `GET /reports/{reportId}` | Отчёт. |
| Analyze | `GET /reports/by-submission/{submissionId}` | Отчёт по сдаче. |
| Analyze | `GET /assignments/{assignmentId}/reports` | Сводка по заданию. |
| оба | `GET /health` | Проверка живости. |

### Пример ответа на сдачу

```json
{
  "submission": {
    "submissionId": "0f8f6a43-...",
    "studentName": "Иванов Иван",
    "assignmentId": "hw3",
    "fileName": "good-csharp.zip",
    "sizeBytes": 771,
    "sha256": "5c1e...",
    "submittedAt": "2026-12-06T18:00:00Z"
  },
  "report": {
    "reportId": "a1b2...",
    "submissionId": "0f8f6a43-...",
    "status": "Passed",
    "success": true,
    "projectType": "C# (.NET)",
    "sourceFileCount": 1,
    "summary": "Зелёный билд: C# (.NET), исходников — 1, все проверки пройдены.",
    "checks": [
      { "name": "file_not_empty",  "status": "Passed", "message": "Размер файла: 771 Б." },
      { "name": "file_format",     "status": "Passed", "message": "Zip-архив открыт: файлов — 3, ..." },
      { "name": "sources_present", "status": "Passed", "message": "Тип проекта: C# (.NET); файлов исходников: 1." },
      { "name": "build_manifest",  "status": "Passed", "message": "Файл(ы) сборки на месте и корректны: HelloBuild/HelloBuild.csproj." },
      { "name": "entry_point",     "status": "Passed", "message": "Точка входа: HelloBuild/Program.cs (метод Main)." },
      { "name": "syntax_brackets", "status": "Passed", "message": "Скобки, строки и комментарии сбалансированы (проверено файлов: 1)." },
      { "name": "encoding",        "status": "Passed", "message": "Все исходники — текст в UTF-8." },
      { "name": "readme",          "status": "Passed", "message": "README найден: HelloBuild/README.md." },
      { "name": "no_build_junk",   "status": "Passed", "message": "Лишних артефактов (bin/obj, node_modules, .idea, .DS_Store...) нет." }
    ],
    "analyzedAt": "2026-12-06T18:00:00Z",
    "durationMs": 3,
    "analysisRuns": 1
  }
}
```

### Формат ошибок

Любая ошибка — JSON с машинным кодом, человеческим текстом и именем сервиса-виновника:

```json
{
  "error": "file_storing_unavailable",
  "message": "Сервис хранения файлов (File Storing Service) недоступен: не удалось установить соединение. Попробуйте позже.",
  "service": "file-storing"
}
```

Ошибки валидации (нет файла, пустое имя) — стандартный `ValidationProblemDetails` ASP.NET Core с кодом 400.

---

## Сценарий сдачи end-to-end

```mermaid
sequenceDiagram
    actor S as Студент
    participant G as API Gateway
    participant ST as File Storing Service
    participant A as File Analysis Service

    S->>G: POST /api/submissions (studentName, assignmentId, file)
    G->>ST: POST /files (multipart: те же поля + файл)
    ST->>ST: файл → диск, SHA-256, запись в storage.db
    ST-->>G: 201 { id, studentName, assignmentId, fileName, ... }
    G->>A: POST /reports { submissionId }
    A->>ST: GET /files/{id}
    ST-->>A: метаданные
    A->>ST: GET /files/{id}/content
    ST-->>A: байты файла
    A->>A: эвристика «на сборку», отчёт → reports.db
    A-->>G: 201 build report
    G-->>S: 201 { submission, report }
```

Пошагово:

1. Клиент отправляет `POST /api/submissions` в gateway: имя студента, идентификатор задания и файл.
   Gateway валидирует запрос (все поля обязательны, файл до 50 МБ).
2. Gateway синхронно вызывает **Store**: `POST /files`, пересылая поля и файл как multipart.
3. Store пишет файл на диск в volume, считает SHA-256, сохраняет запись о сдаче в свою SQLite-базу и
   возвращает метаданные. Идентификатор файла = `submissionId`.
4. Gateway синхронно вызывает **Analyze**: `POST /reports` с `submissionId`.
5. Analyze синхронно вызывает Store: `GET /files/{id}` (метаданные) и `GET /files/{id}/content` (байты).
6. Analyze прогоняет эвристику, сохраняет build report в свою базу и возвращает его gateway.
7. Gateway отвечает клиенту `201 Created` с данными сдачи и отчётом; заголовок `Location` указывает на
   `/api/submissions/{submissionId}`.

Сценарий преподавателя: `GET /api/assignments/{assignmentId}/reports` → gateway берёт сводку отчётов у
Analyze и список сдач у Store, склеивает их и показывает в том числе сдачи, которые ещё не проверены.

---

## Что происходит, если Store или Analyze недоступен

Все межсервисные вызовы идут через `HttpClient` с таймаутом (Store — 30 с, Analyze — 60 с, Analyze → Store —
15 с). Сетевые ошибки и таймауты перехватываются в базовом клиенте gateway (`DownstreamClientBase`) и
превращаются в типизированное исключение, а middleware отдаёт клиенту JSON с понятным текстом. «Молчаливого»
обрыва или пустого 500 не бывает.

| Ситуация | Что получает клиент |
|---|---|
| **Store недоступен** при сдаче | `503` `file_storing_unavailable`, `service: "file-storing"`. Ничего не сохранено, анализ не вызывается — можно просто повторить сдачу позже. |
| **Store не ответил вовремя** | `504` `file_storing_timeout`. |
| **Analyze недоступен** при сдаче | Файл **уже сохранён**. `503` `file_analysis_unavailable` с телом: `submission` (включая `submissionId`), понятное сообщение и `retryUrl` — `POST /api/submissions/{id}/analyze`. Работа не потеряна. |
| **Store упал между сохранением и анализом** | Analyze не может забрать файл и сам отвечает `503` `file_storing_unavailable`; gateway пробрасывает это клиенту вместе с `submissionId` и `retryUrl`. |
| Карточка сдачи, Analyze недоступен | `200`: метаданные из Store, `report: null`, причина в `reportError` (частичная деградация). |
| Сводка по заданию, Store недоступен | `200`: отчёты из Analyze и предупреждение в `warning`. |
| Сводка по заданию, Analyze недоступен | `503` `file_analysis_unavailable`. |
| Сервис вернул внутреннюю ошибку 5xx | `502` с текстом «вернул внутреннюю ошибку». |
| Состояние системы | `GET /api/health` → `503` `{ "status": "degraded", "services": { "file-analysis": "down", ... } }`. |

Как это показать руками:

```bash
docker compose stop file-analysis
curl -X POST http://localhost:8000/api/submissions \
  -F "studentName=Тест" -F "assignmentId=hw3" -F "file=@test-data/good-python.zip"
# → 503 + submissionId + retryUrl

docker compose start file-analysis
curl -X POST http://localhost:8000/api/submissions/<submissionId>/analyze
# → 200 + build report
```

То же самое делает `./scripts/demo.sh`.

---

## Алгоритм «проверки на сборку»

Реально компилировать произвольный код не нужно, поэтому сервис анализа проверяет то, **без чего проект
гарантированно не соберётся**. Проверки идут по порядку; каждая даёт `Passed`, `Warning` или `Failed`.

| № | Проверка (`name`) | Что проверяется | Провал |
|---|---|---|---|
| 1 | `file_not_empty` | Файл не 0 байт. | Пустой файл — дальше не проверяем. |
| 2 | `file_format` | Формат по **сигнатуре** (magic bytes), а не по расширению: zip-архив или одиночный текстовый исходник. Zip открывается, нет повреждений, нет путей с `..` и абсолютных путей (zip-slip), не больше 5000 файлов и 200 МБ в распакованном виде (защита от zip-бомб). RAR/7z/tar.gz распознаются и получают подсказку «упакуйте в zip». | Повреждённый/неподдерживаемый архив, бинарный файл. |
| 3 | `sources_present` | Есть исходники поддерживаемого языка; определяется тип проекта. | Пустой архив, «архив из одного README», только документы. |
| 4 | `build_manifest` | Есть файл сборки и он синтаксически корректен: `.csproj` / `pom.xml` — валидный XML с правильным корнем, `package.json` — валидный JSON, `go.mod` — есть `module`, `Cargo.toml` — есть `[package]`. | C# без `.csproj`; любой битый файл сборки. Для Java/C++/Go/Rust/JS отсутствие файла сборки — предупреждение (можно собрать вручную), для Python — норма. |
| 5 | `entry_point` | Есть точка входа: `static Main` или `Program.cs` с top-level statements (C#), `public static void main` / `fun main` (JVM), `main()` (C/C++), `func main()` (Go), `fn main()` (Rust), `main`/`start` в `package.json` или `index.js` (Node), `main.py` / `if __name__ == "__main__"` (Python). | Нет точки входа. Для библиотек (C# без `OutputType Exe`, Rust с `lib.rs`) и Python — предупреждение. |
| 6 | `syntax_brackets` | Упрощённый лексер с учётом правил языка пропускает комментарии и строковые литералы (включая verbatim/raw-строки C#, text blocks Java, template literals JS, raw-строки Go, `'''`/`"""` Python, символьные литералы и лайфтаймы Rust) и проверяет, что `()`, `[]`, `{}` сбалансированы и правильно вложены, а строки и комментарии закрыты. В отчёте — файл, строка и что не так. | Любой дисбаланс. |
| 7 | `encoding` | Исходники — текст в UTF-8. | Только предупреждение. |
| 8 | `readme` | В архиве есть README. | Только предупреждение. |
| 9 | `no_build_junk` | В архиве нет мусора: `bin/`, `obj/`, `node_modules/`, `.idea/`, `__pycache__/`, `__MACOSX/`, `.DS_Store`, `.exe`/`.dll`/`.class`... Мусор не участвует в определении типа проекта. | Только предупреждение. |

**Итоговый статус:**

- `Passed` — всё пройдено → зелёный билд (`success: true`);
- `PassedWithWarnings` — ошибок нет, есть предупреждения → тоже зелёный билд (`success: true`);
- `Failed` — хотя бы одна проверка провалена → красный билд (`success: false`), в `summary` — первая
  причина.

Поддерживаемые языки: C# (.NET), Java/Kotlin, C/C++, Go, Rust, JavaScript/TypeScript, Python. Если в архиве
файлы сборки нескольких языков (например, .NET-бэкенд и `package.json` фронтенда), тип выбирается по
приоритету в этом порядке; если файлов сборки нет — по самому массовому языку исходников.

**Почему такой алгоритм.** Проверка только размера файла пропускает самые частые реальные причины красного
билда: в архиве только README или бинарники, нет `.csproj`, потерян `Main`, незакрытая скобка после
неаккуратного мерджа, битый `package.json`. Все эти проверки быстрые (миллисекунды), детерминированные,
безопасные — чужой код не исполняется, поэтому песочница не нужна — и дают студенту конкретную причину
с файлом и строкой. Ограничение честное: семантические ошибки (неизвестный тип, опечатка в имени метода)
эвристика не ловит — для этого нужна настоящая сборка.

Тестовые файлы для всех случаев лежат в `test-data/`:

| Файл | Ожидаемый итог |
|---|---|
| `good-csharp.zip` | `Passed` |
| `good-python.zip` | `Passed` |
| `hello.cpp` | `PassedWithWarnings` — нет CMakeLists/Makefile |
| `with-junk.zip` | `PassedWithWarnings` — bin/obj, `__MACOSX`, `.DS_Store`, нет README |
| `broken-braces.zip` | `Failed` — незакрытая `{` |
| `readme-only.zip` | `Failed` — только документация |
| `empty.txt` | `Failed` — 0 байт |
| `java-no-main.zip` | `Failed` — нет точки входа |

---

## Хранение данных

| Сервис | Где | Что |
|---|---|---|
| Store | volume `storing-data` → `/data/files/{id}.bin` | содержимое файлов (имя на диске — GUID, исходное имя только в базе) |
| Store | volume `storing-data` → `/data/storage.db` | таблица `files`: id, studentName, assignmentId, originalFileName, contentType, sizeBytes, sha256, storagePath, uploadedAt |
| Analyze | volume `analysis-data` → `/data/reports.db` | таблица `build_reports`: отчёт на каждую сдачу (повторный анализ перезаписывает его и увеличивает `analysisRuns`), проверки — JSON-колонкой |

Данные переживают `docker compose down` / `up`; удалить их — `docker compose down -v`.

---

## Postman и Swagger

- **Swagger UI gateway:** http://localhost:8000/swagger — все клиентские API с описаниями, кодами ответов
  и схемами; файл можно загрузить прямо из браузера. Swagger есть и у внутренних сервисов (порты 5001, 5002).
- **Postman:** `postman/VyshBuild.postman_collection.json` — импортировать в Postman. Внутри:
  health, сдачи всех тестовых файлов (с тестами «зелёный/красный»), ошибка валидации, карточка сдачи,
  отчёты, повторный анализ, скачивание, сводка по заданию и прямые вызовы внутренних сервисов.
  `submissionId` и `reportId` сохраняются в переменные коллекции автоматически после первой сдачи.
  Файлы указаны относительными путями `test-data/...`: в Postman задайте Settings → General →
  Working directory = корень репозитория (или выберите файлы в запросах заново).

---

## Структура репозитория

```
VyshBuild/
├── docker-compose.yml
├── VyshBuild.sln
├── src/
│   ├── ApiGateway/
│   │   ├── Clients/            # DownstreamClientBase, клиенты к Store и Analyze
│   │   ├── Controllers/        # submissions, assignments, reports, health
│   │   ├── Contracts/          # DTO
│   │   ├── Middleware/         # ошибки → понятный JSON
│   │   └── Dockerfile
│   ├── FileStoringService/
│   │   ├── Controllers/        # /files
│   │   ├── Services/           # LocalFileStorage
│   │   ├── Data/, Entities/    # EF Core + SQLite
│   │   └── Dockerfile
│   └── FileAnalysisService/
│       ├── Analysis/           # BuildAnalyzer, LanguageProfiles, BracketBalanceChecker, ...
│       ├── Clients/            # клиент к Store
│       ├── Controllers/        # /reports, /assignments
│       ├── Services/           # ReportService
│       ├── Data/, Entities/    # EF Core + SQLite
│       └── Dockerfile
├── postman/VyshBuild.postman_collection.json
├── test-data/                  # примеры сдач для проверки алгоритма
└── scripts/
    ├── demo.sh                 # демонстрация через Docker, включая падение сервисов
    └── check.command           # автопроверка всех сценариев без Docker
```
