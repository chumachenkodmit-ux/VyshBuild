#!/usr/bin/env bash
# Демонстрация ВышBuild: нормальный сценарий и падение каждого из сервисов.
# Запуск из корня репозитория после `docker compose up -d --build`:
#   ./scripts/demo.sh
set -uo pipefail

BASE_URL="${BASE_URL:-http://localhost:8000}"
ASSIGNMENT="${ASSIGNMENT:-hw3}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DATA="$ROOT/test-data"

pretty() {
  if command -v jq >/dev/null 2>&1; then jq .; else cat; echo; fi
}

step() {
  printf '\n\033[1;36m=== %s ===\033[0m\n' "$1"
}

submit() {
  curl -s -w '\nHTTP %{http_code}\n' -X POST "$BASE_URL/api/submissions" \
    -F "studentName=$1" -F "assignmentId=$ASSIGNMENT" -F "file=@$2"
}

step "Состояние системы"
curl -s "$BASE_URL/api/health" | pretty

step "Зелёный билд: корректный C#-проект"
submit "Иванов Иван" "$DATA/good-csharp.zip"

step "Красный билд: незакрытая скобка"
submit "Смирнова Мария" "$DATA/broken-braces.zip"

step "Красный билд: архив из одного README"
submit "Попов Денис" "$DATA/readme-only.zip"

step "Сводка по заданию $ASSIGNMENT"
curl -s "$BASE_URL/api/assignments/$ASSIGNMENT/reports" | pretty

step "Падение File Analysis Service: файл сохранится, клиент получит 503 с submissionId"
docker compose -f "$ROOT/docker-compose.yml" stop file-analysis
submit "Кузнецов Олег" "$DATA/good-python.zip"
curl -s "$BASE_URL/api/health" | pretty

step "Поднимаем анализ обратно"
docker compose -f "$ROOT/docker-compose.yml" start file-analysis
sleep 3
echo "Сдачи без отчёта видны в поле notAnalyzed сводки; повторный анализ: POST /api/submissions/{id}/analyze"
curl -s "$BASE_URL/api/assignments/$ASSIGNMENT/reports" | pretty

step "Падение File Storing Service: сдача невозможна, клиент получит 503"
docker compose -f "$ROOT/docker-compose.yml" stop file-storing
submit "Васильев Глеб" "$DATA/hello.cpp"

step "Поднимаем хранилище обратно"
docker compose -f "$ROOT/docker-compose.yml" start file-storing
sleep 3
curl -s "$BASE_URL/api/health" | pretty
