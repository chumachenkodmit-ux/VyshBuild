#!/bin/bash
# Полная проверка ВышBuild без Docker: сборка, запуск трёх сервисов, все сценарии, падения сервисов.
# Запуск: двойной клик в Finder или `bash scripts/check.command`. Результат — в check-log.txt в корне проекта.

cd "$(dirname "$0")/.." || exit 1
ROOT="$PWD"
LOG="$ROOT/check-log.txt"
exec > >(tee "$LOG") 2>&1

export DOTNET_ROLL_FORWARD=Major
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export ASPNETCORE_ENVIRONMENT=Development

if command -v dotnet >/dev/null 2>&1; then
  DOTNET="$(command -v dotnet)"
elif [ -x "$HOME/.dotnet/dotnet" ]; then
  DOTNET="$HOME/.dotnet/dotnet"
elif [ -x /usr/local/share/dotnet/dotnet ]; then
  DOTNET=/usr/local/share/dotnet/dotnet
else
  echo "FATAL: dotnet не найден"; exit 1
fi

STORE=http://localhost:5101
ANALYSIS=http://localhost:5102
GW=http://localhost:8100
DATA="$(mktemp -d)"
PIDS=""
PASS=0
FAIL=0

ok()   { PASS=$((PASS+1)); echo "  [OK]   $1"; }
bad()  { FAIL=$((FAIL+1)); echo "  [FAIL] $1"; }
step() { echo; echo "=== $1 ==="; }

cleanup() {
  for p in $PIDS; do kill "$p" 2>/dev/null; done
  sleep 1
  for p in $PIDS; do kill -9 "$p" 2>/dev/null; done
}
trap cleanup EXIT

# Запускаем собранные dll напрямую (а не через dotnet run), чтобы kill точно останавливал сервис.
run_service() {
  local name="$1" url="$2"
  ( cd "src/$name/bin/Debug/net8.0" && exec "$DOTNET" "$name.dll" --urls "$url" ) >>"$DATA/$name.log" 2>&1 &
}
start_storing() {
  export Storage__DataDirectory="$DATA/storing"
  run_service FileStoringService "$STORE"; STORING_PID=$!; PIDS="$PIDS $STORING_PID"
}
start_analysis() {
  export Analysis__DataDirectory="$DATA/analysis" Analysis__FileStoringUrl="$STORE/"
  run_service FileAnalysisService "$ANALYSIS"; ANALYSIS_PID=$!; PIDS="$PIDS $ANALYSIS_PID"
}
start_gateway() {
  export Services__FileStoringUrl="$STORE/" Services__FileAnalysisUrl="$ANALYSIS/"
  run_service ApiGateway "$GW"; GATEWAY_PID=$!; PIDS="$PIDS $GATEWAY_PID"
}
wait_up() {
  for _ in $(seq 1 60); do
    curl -s -o /dev/null "$1/health" 2>/dev/null && return 0
    curl -s -o /dev/null "$1/api/health" 2>/dev/null && return 0
    sleep 1
  done
  return 1
}

# req METHOD URL [curl args...] → печатает код и тело, кладёт их в $CODE и $BODY
req() {
  local method="$1" url="$2"; shift 2
  local out
  out="$(curl -s -X "$method" -w $'\n%{http_code}' "$url" "$@")"
  CODE="${out##*$'\n'}"
  BODY="${out%$'\n'*}"
  echo "  $method $url -> $CODE"
  echo "  $(echo "$BODY" | head -c 1500)"
}
submit() {
  req POST "$GW/api/submissions" -F "studentName=$1" -F "assignmentId=hw3" -F "file=@$2"
}
json_field() { echo "$BODY" | grep -o "\"$1\":\"[^\"]*\"" | head -1 | cut -d'"' -f4; }
expect_code() { [ "$CODE" = "$1" ] && ok "$2 (HTTP $CODE)" || bad "$2: ожидался HTTP $1, получен $CODE"; }
expect_body() { echo "$BODY" | grep -q "$1" && ok "$2" || bad "$2: в ответе нет $1"; }

step "Окружение"
sw_vers 2>/dev/null
"$DOTNET" --list-sdks
"$DOTNET" --list-runtimes | grep -i aspnetcore
command -v docker >/dev/null && docker --version || echo "docker: не установлен"

step "Сборка"
if "$DOTNET" build VyshBuild.sln -c Debug -v minimal; then
  ok "dotnet build"
else
  bad "dotnet build"; echo "BUILD FAILED — дальше не идём"; exit 1
fi

step "Запуск сервисов"
start_storing; start_analysis; start_gateway
wait_up "$STORE" && ok "File Storing поднялся" || bad "File Storing не поднялся"
wait_up "$ANALYSIS" && ok "File Analysis поднялся" || bad "File Analysis не поднялся"
wait_up "$GW" && ok "Gateway поднялся" || bad "Gateway не поднялся"

step "Swagger"
for u in "$STORE" "$ANALYSIS" "$GW"; do
  req GET "$u/swagger/v1/swagger.json" >/dev/null
  [ "$CODE" = 200 ] && ok "swagger.json $u" || bad "swagger.json $u ($CODE)"
done

step "Health"
req GET "$GW/api/health"; expect_code 200 "все сервисы живы"

step "Сдачи (ожидаемый статус в скобках)"
submit "Иванов Иван" test-data/good-csharp.zip; expect_code 201 "good-csharp"; expect_body '"status":"Passed"' "good-csharp → Passed"
SUB_ID="$(echo "$BODY" | grep -o '"submissionId":"[^"]*"' | head -1 | cut -d'"' -f4)"
REPORT_ID="$(json_field reportId)"
submit "Петрова Анна" test-data/good-python.zip;     expect_body '"status":"Passed"' "good-python → Passed"
submit "Сидоров Пётр" test-data/hello.cpp;           expect_body '"status":"PassedWithWarnings"' "hello.cpp → PassedWithWarnings"
submit "Кузнецов Олег" test-data/with-junk.zip;      expect_body '"status":"PassedWithWarnings"' "with-junk → PassedWithWarnings"
submit "Смирнова Мария" test-data/broken-braces.zip; expect_body '"status":"Failed"' "broken-braces → Failed"
submit "Попов Денис" test-data/readme-only.zip;      expect_body '"status":"Failed"' "readme-only → Failed"
submit "Васильев Глеб" test-data/empty.txt;          expect_body '"status":"Failed"' "empty → Failed"
submit "Новикова Ольга" test-data/java-no-main.zip;  expect_body '"status":"Failed"' "java-no-main → Failed"
submit "Кириллица Тест" "test-data/hello.cpp";       expect_code 201 "повторная сдача"

step "Валидация"
req POST "$GW/api/submissions" -F "studentName=Без файла" -F "assignmentId=hw3"; expect_code 400 "сдача без файла"
req GET "$GW/api/submissions/00000000-0000-0000-0000-000000000001"; expect_code 404 "несуществующая сдача"

step "Чтение"
req GET "$GW/api/submissions/$SUB_ID";        expect_code 200 "карточка сдачи"
req GET "$GW/api/submissions/$SUB_ID/report"; expect_code 200 "отчёт сдачи"
req GET "$GW/api/reports/$REPORT_ID";         expect_code 200 "отчёт по reportId"
req GET "$GW/api/submissions?assignmentId=hw3"; expect_code 200 "список сдач"
req POST "$GW/api/submissions/$SUB_ID/analyze"; expect_code 200 "повторный анализ"; expect_body '"analysisRuns":2' "analysisRuns увеличился"
curl -s -o "$DATA/downloaded.zip" -w "  GET file -> %{http_code}\n" "$GW/api/submissions/$SUB_ID/file"
cmp -s "$DATA/downloaded.zip" test-data/good-csharp.zip && ok "скачанный файл совпадает с исходным" || bad "скачанный файл отличается"
req GET "$GW/api/assignments/hw3/reports"; expect_code 200 "сводка по заданию"; expect_body '"successRate"' "в сводке есть successRate"

step "Падение File Analysis"
kill "$ANALYSIS_PID" 2>/dev/null; sleep 2
submit "Упавший Анализ" test-data/good-python.zip; expect_code 503 "сдача при упавшем анализе"
expect_body '"submissionId"' "в ответе есть submissionId"; expect_body '"retryUrl"' "в ответе есть retryUrl"
PENDING_ID="$(echo "$BODY" | grep -o '"submissionId":"[^"]*"' | head -1 | cut -d'"' -f4)"
req GET "$GW/api/health"; expect_code 503 "health = degraded"
req GET "$GW/api/submissions/$PENDING_ID"; expect_code 200 "карточка без отчёта"; expect_body '"reportError"' "есть reportError"
req GET "$GW/api/assignments/hw3/reports"; expect_code 503 "сводка без анализа"
start_analysis; wait_up "$ANALYSIS" && ok "анализ снова поднят" || bad "анализ не поднялся"
req GET "$GW/api/assignments/hw3/reports"; expect_body "$PENDING_ID" "непроверенная сдача видна в notAnalyzed"
req POST "$GW/api/submissions/$PENDING_ID/analyze"; expect_code 200 "повторный анализ после восстановления"

step "Падение File Storing"
kill "$STORING_PID" 2>/dev/null; sleep 2
submit "Упавшее Хранилище" test-data/hello.cpp; expect_code 503 "сдача при упавшем хранилище"; expect_body 'file_storing_unavailable' "код file_storing_unavailable"
req GET "$GW/api/submissions/$SUB_ID"; expect_code 503 "карточка при упавшем хранилище"
req GET "$GW/api/assignments/hw3/reports"; expect_code 200 "сводка при упавшем хранилище"; expect_body '"warning"' "есть warning"
req POST "$GW/api/submissions/$SUB_ID/analyze"; expect_code 503 "анализ при упавшем хранилище"
start_storing; wait_up "$STORE" && ok "хранилище снова поднято" || bad "хранилище не поднялось"
req GET "$GW/api/health"; expect_code 200 "health снова ok"

step "Docker"
if command -v docker >/dev/null 2>&1; then
  docker compose config -q && ok "docker-compose.yml валиден" || bad "docker-compose.yml невалиден"
  docker compose build && ok "docker compose build" || bad "docker compose build"
else
  echo "  Docker не установлен — проверка контейнеров пропущена"
fi

step "Логи сервисов (ошибки)"
grep -h -i -E "fail|exception|error" "$DATA"/*.log | grep -v -E "file_storing_unavailable|Зависимость|DependencyException|недоступ" | head -40

echo
echo "=== ИТОГ: OK=$PASS FAIL=$FAIL ==="
echo "Лог сохранён: $LOG"
