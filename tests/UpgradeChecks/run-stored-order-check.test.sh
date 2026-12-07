#!/bin/sh
# Checks how run-stored-order-check.sh decides its result, with a stand-in "dotnet" on PATH in
# place of the writer, SQL Server and the reader test. The real end-to-end run needs SQL Server;
# these cases cover the script's own decisions:
#   - a writer that refuses an existing database, or fails after creating its own, fails the check;
#   - the script never asks the writer to do anything but write, so it never deletes a database;
#   - a non-zero "dotnet test" exit fails the check even with a passing results file.
set -eu

script_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
check_script="$script_dir/run-stored-order-check.sh"

scratch_dir=$(mktemp -d)
trap 'rm -rf "$scratch_dir"' EXIT
mkdir "$scratch_dir/bin"

# The stand-in reads FAKE_WRITE (ok, refuse, fail-after-create), FAKE_TEST_STATUS and
# FAKE_TEST_OUTCOME, and appends each writer command to FAKE_LOG.
cat > "$scratch_dir/bin/dotnet" <<'FAKE'
#!/bin/sh
case "$1" in
    --list-runtimes) echo "Microsoft.NETCore.App 6.0.36 [/usr/share/dotnet/shared/Microsoft.NETCore.App]"; exit 0 ;;
    build) exit 0 ;;
    run)
        while [ "$1" != "--" ]; do shift; done
        echo "$2" >> "$FAKE_LOG"
        if [ "$2" = write ] && [ "$FAKE_WRITE" = ok ]; then
            echo '{}' > "$3"
            exit 0
        fi
        exit 1
        ;;
    test)
        while [ $# -gt 0 ]; do
            case "$1" in
                --results-directory) results_dir=$2 ;;
                --logger) log_file=${2#*LogFileName=} ;;
            esac
            shift
        done
        printf '<TestRun><Results><UnitTestResult testName="Microsoft.eShopWeb.IntegrationTests.UpgradeChecks.%s" outcome="%s" /></Results></TestRun>\n' \
            "StoredOrderUpgradeCheck.OrdersSavedByDotNet6ReadBackIntactOnSqlServer" "$FAKE_TEST_OUTCOME" > "$results_dir/$log_file"
        exit "$FAKE_TEST_STATUS"
        ;;
esac
exit 1
FAKE
chmod +x "$scratch_dir/bin/dotnet"

failures=0
fail() {
    echo "FAIL $1" >&2
    failures=$((failures + 1))
}

# run_check <write> <test status> <test outcome>; sets run_status, run_log and run_stderr.
run_check() {
    run_log="$scratch_dir/log.$(od -An -N4 -tx1 /dev/urandom | tr -d ' \n')"
    : > "$run_log"
    run_stderr="$run_log.stderr"
    run_status=0
    PATH="$scratch_dir/bin:$PATH" ESHOP_UPGRADE_CHECK_SERVER="Server=fake" \
        FAKE_LOG="$run_log" FAKE_WRITE=$1 FAKE_TEST_STATUS=$2 FAKE_TEST_OUTCOME=$3 \
        sh "$check_script" > /dev/null 2> "$run_stderr" || run_status=$?
}

# expect_only_write <case>: the writer was asked to write and nothing else.
expect_only_write() {
    [ "$(cat "$run_log")" = write ] || fail "$1: the writer was asked for '$(tr '\n' ' ' < "$run_log")', not only write"
}

run_check refuse 0 Passed
[ "$run_status" -ne 0 ] || fail "writer refused the database: the check passed"
expect_only_write "writer refused the database"

run_check fail-after-create 0 Passed
[ "$run_status" -ne 0 ] || fail "writer failed after creating: the check passed"
expect_only_write "writer failed after creating"

run_check ok 1 Passed
[ "$run_status" -ne 0 ] || fail "dotnet test exited 1: the check passed"
grep -q "dotnet test exited with status 1" "$run_stderr" || fail "dotnet test exited 1: the failure does not name the exit status"

run_check ok 0 Passed
[ "$run_status" -eq 0 ] || fail "successful run: the check failed: $(cat "$run_stderr")"
expect_only_write "successful run"

if [ "$failures" -ne 0 ]; then
    echo "$failures upgrade check script case(s) failed." >&2
    exit 1
fi
echo "All upgrade check script cases passed."
