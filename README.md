# ВышBuild

ДЗ №3 по КПО: микросервисная система для проверки сдач домашек «на сборку».

Чумаченко Дмитрий, БПИ257

Студент отправляет работу (имя, задание, файл), система сохраняет файл, сразу проверяет его и сохраняет отчёт. Преподаватель может посмотреть сводку по заданию: у кого собралось, у кого нет и почему.

Написано на C# (ASP.NET Core 8), база у каждого сервиса своя (SQLite через EF Core), Swagger через Swashbuckle, всё поднимается через Docker Compose.

## Запуск

```bash
docker compose up --build
```

После этого:

- http://localhost:8000/swagger — API Gateway, через него работают все запросы
- http://localhost:5001/swagger — File Storing Service (для отладки)
- http://localhost:5002/swagger — File Analysis Service (для отладки)

Пример сдачи через curl:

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

Можно запустить и без докера, каждый сервис отдельно:

```bash
dotnet run --project src/FileStoringService --urls http://localhost:5001
dotnet run --project src/FileAnalysisService --urls http://localhost:5002
dotnet run --project src/ApiGateway --urls http://localhost:8000
```

Ещё есть два скрипта:

- `scripts/demo.sh` — прогоняет основной сценарий через docker и по очереди останавливает сервисы, чтобы показать обработку ошибок
- `scripts/check.command` — собирает проект без докера, поднимает сервисы и прогоняет все сценарии (результат пишется в `check-log.txt`)

## Архитектура

Три сервиса:

**File Storing Service** — только хранит файлы. Принимает файл вместе с данными о сдаче (кто сдал, какое задание), кладёт файл на диск, а в базу пишет имя файла, размер, SHA-256 и время загрузки. Отдаёт метаданные и сам файл. Про проверки ничего не знает.

**File Analysis Service** — проверяет работы. Получает id сдачи, сам скачивает файл из Storing, проверяет его и сохраняет отчёт в свою базу. Также отдаёт отчёты и сводку по заданию.

**API Gateway** — единственная точка входа для клиента. Принимает запросы, вызывает нужные сервисы и при сдаче работы сначала сохраняет файл, потом запускает проверку. Своей базы у него нет. Если какой-то сервис не отвечает, gateway возвращает нормальную ошибку с текстом.

Почему я сделал именно так:

- Данные о сдаче хранятся в Storing вместе с файлом, потому что это по сути метаданные файла. Так не получится ситуации, когда файл есть, а записи о сдаче нет.
- Analysis сам забирает файл по id, а не получает его от gateway. Так файл не гоняется по сети лишний раз, и проверку можно перезапустить для уже сохранённой сдачи.
- В отчёте Analysis дублирует имя студента и задание, чтобы сводку можно было собрать одним запросом к своей базе.
- Общей базы нет, сервисы общаются только по HTTP.

## API

Всё, что нужно клиенту, идёт через gateway (порт 8000):

| Метод | Путь | Описание |
|---|---|---|
| POST | `/api/submissions` | сдать работу (form-data: `studentName`, `assignmentId`, `file`) |
| GET | `/api/submissions?assignmentId=hw3` | список сдач |
| GET | `/api/submissions/{id}` | сдача + отчёт |
| GET | `/api/submissions/{id}/report` | отчёт по сдаче |
| POST | `/api/submissions/{id}/analyze` | перезапустить проверку |
| GET | `/api/submissions/{id}/file` | скачать файл |
| GET | `/api/assignments/{assignmentId}/reports` | сводка по заданию для преподавателя |
| GET | `/api/reports/{reportId}` | отчёт по id |
| GET | `/api/health` | какие сервисы сейчас доступны |

Внутренние эндпоинты:

- Storing: `POST /files`, `GET /files`, `GET /files/{id}`, `GET /files/{id}/content`
- Analysis: `POST /reports` (тело `{"submissionId": "..."}`), `GET /reports/{id}`, `GET /reports/by-submission/{id}`, `GET /assignments/{id}/reports`
- у обоих есть `GET /health`

Ошибки всегда приходят в JSON, например:

```json
{
  "error": "file_storing_unavailable",
  "message": "Сервис хранения файлов (File Storing Service) недоступен: не удалось установить соединение. Попробуйте позже.",
  "service": "file-storing"
}
```

## Как проходит сдача

1. Клиент отправляет `POST /api/submissions` в gateway.
2. Gateway пересылает файл и поля в Storing (`POST /files`).
3. Storing сохраняет файл и запись в базе и возвращает метаданные. id файла — это и есть id сдачи.
4. Gateway вызывает Analysis (`POST /reports` с id сдачи).
5. Analysis запрашивает у Storing метаданные (`GET /files/{id}`) и сам файл (`GET /files/{id}/content`).
6. Analysis проверяет файл, сохраняет отчёт и возвращает его gateway.
7. Gateway отвечает клиенту `201` с данными сдачи и отчётом.

Для сводки (`GET /api/assignments/{id}/reports`) gateway берёт отчёты из Analysis и список сдач из Storing. Сдачи, по которым отчёта нет, показываются отдельно в поле `notAnalyzed`.

## Если сервис недоступен

У всех запросов между сервисами стоит таймаут. Ошибки сети ловятся в базовом клиенте gateway (`DownstreamClientBase`), а middleware превращает их в понятный ответ.

- **Storing недоступен.** При сдаче клиент получает `503 file_storing_unavailable`, ничего не сохраняется, можно просто повторить позже.
- **Analysis недоступен.** Файл к этому моменту уже сохранён. Клиент получает `503`, в ответе есть `submissionId` и `retryUrl`, по которому можно потом запустить проверку (`POST /api/submissions/{id}/analyze`). Сдача не теряется.
- **Storing упал между сохранением и проверкой.** Analysis не может скачать файл и возвращает `503`, gateway передаёт это клиенту вместе с id сдачи.
- **Таймаут** — `504`, внутренняя ошибка сервиса — `502`.
- Если открыть сдачу, когда Analysis лежит, данные о сдаче всё равно вернутся, а в `reportError` будет причина.
- Если открыть сводку, когда лежит Storing, отчёты вернутся с предупреждением в `warning`.
- `GET /api/health` показывает, какой сервис упал.

Проверить руками:

```bash
docker compose stop file-analysis
curl -X POST http://localhost:8000/api/submissions \
  -F "studentName=Тест" -F "assignmentId=hw3" -F "file=@test-data/good-python.zip"
# 503, в ответе submissionId

docker compose start file-analysis
curl -X POST http://localhost:8000/api/submissions/<submissionId>/analyze
# 200, отчёт
```

## Алгоритм проверки

Настоящей компиляции нет, проверка эвристическая. Я проверяю то, без чего проект точно не соберётся. Каждая проверка даёт `Passed`, `Warning` или `Failed`:

1. **Файл не пустой.** Если 0 байт — сразу `Failed`.
2. **Формат.** Определяю по первым байтам, а не по расширению. Принимаю zip-архив или один текстовый файл с кодом. Архив должен открываться, в нём не должно быть путей с `..`, и есть ограничения на количество и размер файлов (защита от zip-бомб). Для rar/7z/tar.gz пишу, что нужен zip.
3. **Есть исходники.** Ищу файлы поддерживаемых языков и определяю тип проекта. Архив с одним README не пройдёт.
4. **Файл сборки.** Проверяю, что он есть и не битый: `.csproj` и `pom.xml` должны парситься как XML, `package.json` — как JSON и т.д. Для C# без `.csproj` — ошибка. Для Java, C++, Go, Rust, JS — предупреждение (собрать можно и руками). Для Python не обязателен.
5. **Точка входа.** `Main` или `Program.cs` для C#, `main` для Java/Kotlin/C/C++/Go/Rust, `main`/`start` в `package.json` для Node, `main.py` или `if __name__ == "__main__"` для Python. Для библиотек и Python отсутствие точки входа — только предупреждение.
6. **Скобки.** Простой лексер пропускает строки и комментарии и проверяет, что все `()`, `[]`, `{}` закрыты в правильном порядке. В отчёте пишется файл и строка с ошибкой.
7. **Кодировка UTF-8** — только предупреждение.
8. **Есть README** — только предупреждение.
9. **Нет мусора** (`bin/`, `obj/`, `node_modules/`, `.idea/`, `.DS_Store` и т.п.) — только предупреждение.

Итог: если есть хотя бы один `Failed`, билд красный (`success: false`). Если ошибок нет, билд зелёный (`Passed` или `PassedWithWarnings`).

Поддерживаются C#, Java/Kotlin, C/C++, Go, Rust, JS/TS и Python.

Почему так: если проверять только размер файла, пройдут архивы с одним README, проекты без `.csproj`, код с незакрытой скобкой. Мои проверки ловят именно такие частые ошибки, работают быстро и не запускают чужой код. Минус в том, что ошибки типа опечатки в имени метода так не найти, для этого нужна настоящая сборка.

В папке `test-data` лежат примеры:

| Файл | Результат |
|---|---|
| `good-csharp.zip` | Passed |
| `good-python.zip` | Passed |
| `hello.cpp` | PassedWithWarnings (нет CMakeLists/Makefile) |
| `with-junk.zip` | PassedWithWarnings (bin/obj, .DS_Store, нет README) |
| `broken-braces.zip` | Failed (не закрыта `{`) |
| `readme-only.zip` | Failed (нет кода) |
| `empty.txt` | Failed (пустой файл) |
| `java-no-main.zip` | Failed (нет main) |

## Где хранятся данные

- Storing: файлы в `/data/files`, база `/data/storage.db` (volume `storing-data`)
- Analysis: база `/data/reports.db` (volume `analysis-data`). На одну сдачу один отчёт; при повторной проверке он перезаписывается, а счётчик `analysisRuns` увеличивается.

Данные сохраняются между перезапусками. Удалить всё можно командой `docker compose down -v`.

## Postman и Swagger

- Swagger есть у каждого сервиса, основной — http://localhost:8000/swagger
- Коллекция Postman: `postman/VyshBuild.postman_collection.json`. В ней все запросы, сдачи всех тестовых файлов и прямые запросы к внутренним сервисам. `submissionId` и `reportId` сохраняются в переменные после первой сдачи. Чтобы Postman нашёл файлы из `test-data`, в настройках нужно указать рабочую папку (Settings → General → Working directory) — корень репозитория.

## Структура

```
src/
  ApiGateway/           gateway: контроллеры, клиенты к сервисам, обработка ошибок
  FileStoringService/   хранение файлов
  FileAnalysisService/  проверка и отчёты (сам алгоритм в Analysis/)
postman/                коллекция Postman
test-data/              тестовые сдачи
scripts/                demo.sh и check.command
docker-compose.yml
VyshBuild.sln
```
