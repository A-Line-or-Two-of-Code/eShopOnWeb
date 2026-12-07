#!/bin/sh
# Checks how run-stored-order-check.sh cleans up and decides its result, with a stand-in "dotnet"
# on PATH in place of the writer, SQL Server and the reader test. The real end-to-end run needs
# SQL Server; these cases cover the script's own decisions:
#   - a writer that refuses an existing database leaves it alone (no drop);
#   - a writer that fails after recording ownership has its database dropped;
#   - a failed drop keeps the ownership marker so the drop can be retried;
#   - a non-zero "dotnet test" exit fails the check even with a passing results file.
set -eu

script_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
check_script="$script_dir/run-stored-order-check.sh"
reader_test="StoredOrderUpgradeCheck.OrdersSavedByDotNet6ReadBackIntactOnSqlServer"

scratch_dir=$(mktemp -d)
trap 'rm -rf "$scratch_dir"' EXIT
mkdir "$scratch_dir/bin"

# The stand-in reads FAKE_WRITE (ok, refuse, fail-after-create), FAKE_DROP (ok, fail),
# FAKE_TEST_STATUS and FAKE_TEST_OUTCOME, and appends each writer command to FAKE_LOG.
cat > "$scratch_dir/bin/dotnet" <<'FAKE'
#!/bin/sh
case "$1" in
    --list-runtimes) echo "Microsoft.NETCore.App 6.0.36 [/usr/share/dotnet/shared/Microsoft.NETCore.App]"; exit 0 ;;
    build) exit 0 ;;
    run)
        while [ "$1" != "--" ]; do shift; done
        command=$2
        manifest=$3
        echo "$command" >> "$FAKE_LOG"
        if [ "$command" = write ]; then
            case "$FAKE_WRITE" in
                refuse) exit 1 ;;
                fail-after-create) printf 'db\n00000000-0000-0000-0000-000000000001' > "$manifest.owned"; exit 1 ;;
                ok) printf 'db\n00000000-0000-0000-0000-000000000001' > "$manifest.owned"; echo '{}' > "$manifest"; exit 0 ;;
            esac
        fi
        if [ "$FAKE_DROP" = ok ]; then rm -f "$manifest.owned"; exit 0; fi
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

# run_check <write> <drop> <test status> <test outcome>; sets run_status, run_log and run_stderr.
run_check() {
    run_log="$scratch_dir/log.$$.$(od -An -N4 -tx1 /dev/urandom | tr -d ' \n')"
    : > "$run_log"
    run_stderr="$run_log.stderr"
    run_status=0
    PATH="$scratch_dir/bin:$PATH" ESHOP_UPGRADE_CHECK_SERVER="Server=fake" \
        FAKE_LOG="$run_log" FAKE_WRITE=$1 FAKE_DROP=$2 FAKE_TEST_STATUS=$3 FAKE_TEST_OUTCOME=$4 \
        sh "$check_script" > /dev/null 2> "$run_stderr" || run_status=$?
}

run_check refuse ok 0 Passed
[ "$run_status" -ne 0 ] || fail "refused database: the check passed"
grep -q drop "$run_log" && fail "refused database: cleanup called drop on a database this run did not create"

run_check fail-after-create ok 0 Passed
[ "$run_status" -ne 0 ] || fail "writer failed after creating: the check passed"
grep -q drop "$run_log" || fail "writer failed after creating: cleanup did not drop the database"

run_check ok fail 0 Passed
[ "$run_status" -ne 0 ] || fail "failed drop: the check passed"
kept_marker=$(sed -n 's/.*ownership marker is kept at \([^;]*\);.*/\1/p' "$run_stderr")
if [ -z "$kept_marker" ] || [ ! -f "$kept_marker" ]; then
    fail "failed drop: the ownership marker was not kept for a retry"
else
    rm -rf "$(dirname "$kept_marker")"
fi

run_check ok ok 1 Passed
[ "$run_status" -ne 0 ] || fail "dotnet test exited 1: the check passed"
grep -q "dotnet test exited with status 1" "$run_stderr" || fail "dotnet test exited 1: the failure does not name the exit status"

run_check ok ok 0 Passed
[ "$run_status" -eq 0 ] || fail "successful run: the check failed: $(cat "$run_stderr")"
grep -q drop "$run_log" || fail "successful run: cleanup did not drop the database"

if [ "$failures" -ne 0 ]; then
    echo "$failures upgrade check script case(s) failed." >&2
    exit 1
fi
echo "All upgrade check script cases passed."
