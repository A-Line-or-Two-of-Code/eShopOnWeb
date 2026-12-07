# Sourced by run-stored-order-check.sh and reader-result-check.test.sh.
#
# describe_reader_result_problem <results.trx> <test name>
# Prints why the TRX results file does not show exactly one run of the named test that passed,
# or nothing when it does. "dotnet test" exits 0 when the test is skipped or the filter matches
# nothing, so this check, not that exit code, decides whether the reader really ran.
describe_reader_result_problem() {
    results_file=$1
    expected_test_name=$2
    if [ ! -f "$results_file" ]; then
        echo "no test results file was written."
        return
    fi
    results=$(grep -o '<UnitTestResult [^>]*>' "$results_file" || true)
    result_count=$(printf '%s' "$results" | grep -c 'UnitTestResult' || true)
    if [ "$result_count" -ne 1 ]; then
        echo "expected exactly one test result, found $result_count; the filter must select only $expected_test_name."
        return
    fi
    case $results in
        *"$expected_test_name\""*) ;;
        *)
            echo "the one test result is not $expected_test_name."
            return
            ;;
    esac
    case $results in
        *'outcome="Passed"'*) ;;
        *)
            echo "$expected_test_name did not pass: $(printf '%s' "$results" | grep -o 'outcome="[^"]*"')."
            return
            ;;
    esac
}
