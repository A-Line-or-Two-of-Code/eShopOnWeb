#!/bin/sh
# Checks describe_reader_result_problem against TRX results files shaped like the ones
# "dotnet test --logger trx" writes, so a skipped reader, an empty filter or the wrong test can
# never let the SQL Server upgrade check pass. Only one Passed result for the named test passes.
set -eu

script_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
. "$script_dir/reader-result-check.sh"

reader_test="StoredOrderUpgradeCheck.OrdersSavedByDotNet6ReadBackIntactOnSqlServer"
fixture_dir=$(mktemp -d)
trap 'rm -rf "$fixture_dir"' EXIT
failures=0

# write_trx <file> <UnitTestResult elements...>
write_trx() {
    file=$1
    shift
    {
        echo '<?xml version="1.0" encoding="utf-8"?>'
        echo '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>'
        for result in "$@"; do
            echo "$result"
        done
        echo '</Results></TestRun>'
    } > "$file"
}

# result_element <test name> <outcome>
result_element() {
    echo "<UnitTestResult executionId=\"1\" testId=\"2\" testName=\"Microsoft.eShopWeb.IntegrationTests.UpgradeChecks.$1\" computerName=\"ci\" duration=\"00:00:01\" outcome=\"$2\" testListId=\"3\" />"
}

# expect <case> <file> <expected problem fragment, or empty for no problem>
expect() {
    problem=$(describe_reader_result_problem "$2" "$reader_test")
    if [ -z "$3" ]; then
        [ -z "$problem" ] && return 0
        echo "FAIL $1: expected no problem, got: $problem" >&2
    else
        case $problem in
            *"$3"*) return 0 ;;
        esac
        echo "FAIL $1: expected a problem containing '$3', got: '$problem'" >&2
    fi
    failures=$((failures + 1))
}

write_trx "$fixture_dir/passed.trx" "$(result_element "$reader_test" Passed)"
expect "one passed reader result" "$fixture_dir/passed.trx" ""

write_trx "$fixture_dir/skipped.trx" "$(result_element "$reader_test" NotExecuted)"
expect "skipped reader" "$fixture_dir/skipped.trx" 'did not pass: outcome="NotExecuted"'

write_trx "$fixture_dir/failed.trx" "$(result_element "$reader_test" Failed)"
expect "failed reader" "$fixture_dir/failed.trx" 'did not pass: outcome="Failed"'

write_trx "$fixture_dir/empty.trx"
expect "filter matched no test" "$fixture_dir/empty.trx" "found 0"

write_trx "$fixture_dir/two.trx" "$(result_element "$reader_test" Passed)" "$(result_element "${reader_test}Again" Passed)"
expect "two results" "$fixture_dir/two.trx" "found 2"

write_trx "$fixture_dir/other.trx" "$(result_element "StoredOrderComparisonTests.SomeOtherTest" Passed)"
expect "a different test" "$fixture_dir/other.trx" "is not $reader_test"

expect "no results file" "$fixture_dir/missing.trx" "no test results file"

# A report cut off right after the passing result's opening tag must not count as a pass.
printf '<TestRun><Results><UnitTestResult testName="%s" outcome="Passed">\n' "$reader_test" > "$fixture_dir/truncated.trx"
expect "truncated report" "$fixture_dir/truncated.trx" "not complete XML"

if [ "$failures" -ne 0 ]; then
    echo "$failures reader result check case(s) failed." >&2
    exit 1
fi
echo "All reader result check cases passed."
