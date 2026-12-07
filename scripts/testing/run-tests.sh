#!/usr/bin/env bash
set -euo pipefail
umask 077

readonly testing_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
readonly repo="$(cd -- "$testing_dir/../.." && pwd)"
readonly client="$repo/GentleHealersClient"
readonly api="$repo/GentleHealersApi"
readonly tests="$repo/GentleHealersApi.Tests/GentleHealersApi.Tests.csproj"
readonly sql_endpoint='127.0.0.1,14338'
readonly api_url='http://127.0.0.1:5159'
readonly site_url='http://127.0.0.1:5173'
readonly smtp_port=2525

: "${SQLCMDPASSWORD:?SQLCMDPASSWORD is required for the isolated SQL container.}"
case "$SQLCMDPASSWORD" in
    *[!A-Za-z0-9!_-]*) printf 'Invalid test SQL password format.\n' >&2; exit 1 ;;
esac
export SQLCMDPASSWORD
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_GENERATE_ASPNET_CERTIFICATE=false

readonly run_id="$(openssl rand -hex 6)"
readonly base_db='TestGentleHealers'
readonly story_db="TestGentleHealersStory$run_id"
readonly admin_email="test-admin-$run_id@example.invalid"
# Static, synthetic login for the disposable test catalog.
readonly admin_password='GentleHealersLocalTest!26'
readonly admin_hash='$2a$10$Gp02KTkLE1EkOM.CrrwV.uM1sSsOz2vekN8idvgGZaBUcL3UrUyqW'

results_root="${TEST_RESULTS_DIR:-/tmp/gentlehealers-results}"
mkdir -p -- "$results_root"
readonly results="$(mktemp -d "$results_root/run-$run_id.XXXXXX")"
readonly runtime="$(mktemp -d "${TMPDIR:-/tmp}/gentlehealers-runtime.XXXXXX")"
declare -a children=()
declare -a summaries=()
total=0
passed=0
failed=0
skipped=0
run_failed=0

stop_services() {
    local child
    for child in "${children[@]}"; do
        kill "$child" 2>/dev/null || true
    done
    for child in "${children[@]}"; do
        wait "$child" 2>/dev/null || true
    done
    children=()
}

cleanup() {
    stop_services
    rm -rf -- "$runtime"
}

trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

abort() {
    printf '%s\n' "$1" >&2
    exit 1
}

show_log() {
    local path="$1"
    if [[ -f "$path" ]]; then
        printf '\n--- %s ---\n' "$path" >&2
        tail -n 40 -- "$path" >&2
    fi
}

sqlcmd() {
    /opt/mssql-tools18/bin/sqlcmd -S "$sql_endpoint" -U sa -C -b -I -f 65001 -l 2 "$@"
}

await_sql() {
    local attempt
    for ((attempt = 0; attempt < 120; attempt++)); do
        if sqlcmd -d master -Q 'SET NOCOUNT ON; SELECT 1;' >"$results/sql-startup.log" 2>&1; then
            return
        fi
        sleep 1
    done
    show_log "$results/sql-startup.log"
    abort 'The isolated SQL container did not become ready.'
}

sql_to_log() {
    local log="$1"
    shift
    if ! sqlcmd "$@" >"$log" 2>&1; then
        show_log "$log"
        abort 'A test database setup command failed.'
    fi
}

seed_databases() {
    local database migration
    for database in "$base_db" "$story_db"; do
        sql_to_log "$results/$database-schema.log" \
            -d master -v "TestDatabase=$database" -i "$testing_dir/schema.sql"
        for migration in FixAppointmentSpecialistRole FixAppointmentCancellation RestrictPatientAccessToPractice; do
            sql_to_log "$results/$database-$migration.log" \
                -d "$database" -i "$api/Data/Migrations/$migration.sql"
        done
    done

    sql_to_log "$results/base-test-user.log" -d "$base_db" -Q "
SET NOCOUNT ON;
DECLARE @RoleId int = (SELECT RoleId FROM dbo.Role WHERE Name = N'SystemAdministrator');
IF @RoleId IS NULL THROW 51000, 'SystemAdministrator role is missing.', 1;
INSERT INTO dbo.AppUser (RoleId, Email, PasswordHash, FirstName, LastName, Status, CreatedAt)
VALUES (@RoleId, N'$admin_email', N'$admin_hash', N'Lokale', N'Testbeheerder', N'Active', SYSUTCDATETIME());"
}

create_smtp_certificate() {
    # Trust the short-lived localhost certificate directly in the API process.
    if ! openssl req -new -x509 -newkey rsa:2048 -nodes -days 1 -sha256 \
        -subj '/CN=localhost' \
        -addext 'basicConstraints=critical,CA:TRUE,pathlen:0' \
        -addext 'keyUsage=critical,digitalSignature,keyEncipherment,keyCertSign' \
        -addext 'extendedKeyUsage=serverAuth' \
        -addext 'subjectAltName=DNS:localhost,IP:127.0.0.1' \
        -keyout "$runtime/smtp.key" -out "$runtime/smtp.pem" >"$results/smtp-certificate.log" 2>&1; then
        show_log "$results/smtp-certificate.log"
        abort 'Could not create the local SMTP certificate.'
    fi
}

await_portal() {
    local directory="$1"
    local status attempt child
    for ((attempt = 0; attempt < 60; attempt++)); do
        for child in "${children[@]}"; do
            if ! kill -0 "$child" 2>/dev/null; then
                return 1
            fi
        done
        status="$(curl --silent --noproxy '*' --max-time 2 --output /dev/null \
            --write-out '%{http_code}' --header 'Content-Type: application/json' \
            --data '{}' "$site_url/api/auth/login" || true)"
        if [[ "$status" == 400 ]] && grep -Fxq "SMTP_READY=$smtp_port" "$directory/smtp.log"; then
            return
        fi
        sleep 1
    done
    return 1
}

read_counts() {
    node --input-type=module - "$1" "$2" <<'EOF'
import { readFileSync } from 'node:fs'

const [format, path] = process.argv.slice(2)
const source = readFileSync(path, 'utf8')
let counts

switch (format) {
  case 'tap': {
    const count = (name) => [...source.matchAll(new RegExp('^# ' + name + ' (\\d+)\\r?$', 'gm'))].at(-1)?.[1]
    counts = ['tests', 'pass', 'fail', 'skipped'].map((name) => Number(count(name)))
    break
  }
  case 'vitest': {
    const report = JSON.parse(source)
    counts = [
      report.numTotalTests,
      report.numPassedTests,
      report.numFailedTests,
      report.numPendingTests + report.numTodoTests,
    ]
    break
  }
  case 'trx': {
    const element = source.match(/<Counters\s[^>]+>/)?.[0] ?? ''
    const count = (name) => Number(element.match(new RegExp('\\b' + name + '="(\\d+)"'))?.[1])
    const tests = count('total')
    const passed = count('passed')
    const executed = count('executed')
    counts = [tests, passed, executed - passed, tests - executed]
    break
  }
  default:
    throw new Error('Unsupported test report format: ' + format)
}

if (!counts.every((value) => Number.isSafeInteger(value) && value >= 0)
    || counts[0] === 0 || counts[0] !== counts[1] + counts[2] + counts[3]) {
  throw new Error('Invalid test totals in ' + path + ': ' + counts.join(', '))
}

console.log(counts.join(' '))
EOF
}

record_result() {
    local label="$1" format="$2" report="$3" log="$4" exit_code="$5"
    local counts suite_total suite_passed suite_failed suite_skipped summary
    if ! counts="$(read_counts "$format" "$report")"; then
        summaries+=("$label: no results")
        run_failed=1
        show_log "$log"
        return
    fi

    read -r suite_total suite_passed suite_failed suite_skipped <<<"$counts"
    printf -v summary '%s: %d passed, %d failed, %d skipped (%d total)' \
        "$label" "$suite_passed" "$suite_failed" "$suite_skipped" "$suite_total"
    summaries+=("$summary")
    total=$((total + suite_total))
    passed=$((passed + suite_passed))
    failed=$((failed + suite_failed))
    skipped=$((skipped + suite_skipped))
    if ((exit_code != 0 || suite_failed != 0 || suite_skipped != 0)); then
        run_failed=1
        show_log "$log"
    fi
}

run_frontend() {
    local node_exit=0 vitest_exit=0
    local -a node_tests=()
    mapfile -d '' -t node_tests < <(find "$client/src" -type f -name '*.node-test.js' -print0 | sort -z)
    if ((${#node_tests[@]} == 0)); then
        abort 'No Node tests were discovered.'
    fi

    printf 'Running Node and Vitest tests\n'
    (cd -- "$client" && node --test --test-reporter=tap "${node_tests[@]}") \
        >"$results/node.log" 2>&1 || node_exit=$?
    record_result Node tap "$results/node.log" "$results/node.log" "$node_exit"

    (cd -- "$client" && npm test -- --reporter=json --outputFile "$results/vitest.json") \
        >"$results/vitest.log" 2>&1 || vitest_exit=$?
    record_result Vitest vitest "$results/vitest.json" "$results/vitest.log" "$vitest_exit"
}

run_browser_suite() {
    local label="$1" database="$2" filter="$3" workers="$4"
    local directory="$results/$label" mail="$runtime/$label/mail" settings="$runtime/$label/settings"
    local mail_user="smtp-$database@example.invalid"
    local mail_password jwt_key connection exit_code=0
    local -a test_environment=()
    mail_password="$(openssl rand -hex 16)"
    jwt_key="$(openssl rand -hex 32)"
    connection="Server=$sql_endpoint;Database=$database;User ID=sa;Password=$SQLCMDPASSWORD;Encrypt=True;TrustServerCertificate=True"
    mkdir -p -- "$directory" "$mail" "$settings"

    printf 'Running %s tests\n' "$label"
    LOCAL_TEST_SMTP_USERNAME="$mail_user" \
        LOCAL_TEST_SMTP_PASSWORD="$mail_password" \
        LOCAL_TEST_SMTP_CERT="$runtime/smtp.pem" \
        LOCAL_TEST_SMTP_KEY="$runtime/smtp.key" \
        node "$testing_dir/mail-sink.mjs" "$smtp_port" "$mail" >"$directory/smtp.log" 2>&1 &
    children+=("$!")

    (
        cd -- "$api"
        exec env \
            ConnectionStrings__DefaultConnection="$connection" \
            ASPNETCORE_ENVIRONMENT=Testing DOTNET_ENVIRONMENT=Testing ASPNETCORE_URLS="$api_url" \
            HOME="$settings" APPDATA="$settings" LOCALAPPDATA="$settings" XDG_CONFIG_HOME="$settings" \
            DOTNET_USER_SECRETS_FALLBACK_DIR="$settings" AppSettings__PortalBaseUrl="$site_url" \
            Jwt__Key="$jwt_key" Jwt__Issuer="GentleHealers-$database" Jwt__Audience="GentleHealersClient-$run_id" \
            Email__SmtpHost=localhost Email__SmtpPort="$smtp_port" Email__Username="$mail_user" \
            Email__AppPassword="$mail_password" Email__FromAddress="$mail_user" \
            SSL_CERT_FILE="$runtime/smtp.pem" \
            GoogleCalendar__ClientId=local-test GoogleCalendar__ClientSecret=local-test \
            GoogleCalendar__RedirectUri="$site_url/api/google-calendar/callback" \
            GoogleCalendar__FrontendSettingsUrl="$site_url/specialist/agenda-koppeling" \
            HTTP_PROXY=http://127.0.0.1:1 HTTPS_PROXY=http://127.0.0.1:1 ALL_PROXY=http://127.0.0.1:1 \
            NO_PROXY=localhost,127.0.0.1 \
            dotnet bin/Release/net11.0/GentleHealersApi.dll
    ) >"$directory/api.log" 2>&1 &
    children+=("$!")

    (
        cd -- "$client"
        exec env VITE_API_BASE_URL="$api_url" node ./node_modules/vite/bin/vite.js preview \
            --host 127.0.0.1 --port 5173 --strictPort
    ) >"$directory/client.log" 2>&1 &
    children+=("$!")

    if ! await_portal "$directory"; then
        show_log "$directory/api.log"
        show_log "$directory/client.log"
        show_log "$directory/smtp.log"
        abort 'The isolated test portal did not become ready.'
    fi

    if [[ "$database" == "$story_db" ]]; then
        test_environment=(
            "GH_STORY_SITE_URL=$site_url"
            "GH_STORY_SQL=$connection"
            "GH_STORY_MAIL_DIRECTORY=$mail"
        )
    else
        test_environment=(
            "GENTLEHEALERS_BROWSER_TEST_EMAIL=$admin_email"
            "GENTLEHEALERS_BROWSER_TEST_PASSWORD=$admin_password"
        )
    fi

    env ConnectionStrings__DefaultConnection="$connection" GENTLEHEALERS_BROWSER_TEST_URL="$site_url" \
        "${test_environment[@]}" dotnet test "$tests" -c Release --no-build --no-restore \
        --filter "$filter" --logger 'trx;LogFileName=result.trx' --results-directory "$directory" \
        -- "MSTest.Parallelize.Workers=$workers" >"$directory/test.log" 2>&1 || exit_code=$?
    stop_services
    record_result "$label" trx "$directory/result.trx" "$directory/test.log" "$exit_code"
}

printf 'Test results in %s\n' "$results"
case "${GH_TEST_SUITE:-all}" in
    all) run_frontend ;;
    dotnet) ;;
    *) abort 'GH_TEST_SUITE must be all or dotnet.' ;;
esac
printf 'Creating two disposable test databases\n'
await_sql
seed_databases
create_smtp_certificate

readonly calendar_filter='TestCategory!~TC-5.9&FullyQualifiedName!~US_5_9'
base_filter="$calendar_filter"
story_filter=''
for story in US_2_4_AppointmentChangesTests US_9_2_PatientPracticeImportTests \
    US_9_3_PatientProfileTests US_9_6_StaffAccountTests; do
    base_filter+="&FullyQualifiedName!~$story"
    story_filter+="${story_filter:+|}FullyQualifiedName~$story"
done

run_browser_suite .NET "$base_db" "$base_filter" 3
run_browser_suite Selenium "$story_db" "($story_filter)&$calendar_filter" 1
{
    printf '%s\n' "${summaries[@]}"
    printf 'Total: %d passed, %d failed, %d skipped (%d total)\n' "$passed" "$failed" "$skipped" "$total"
} | tee "$results/summary.txt"
exit "$run_failed"
