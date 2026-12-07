# Sourced by run-stored-order-check.sh and reader-result-check.test.sh.
#
# describe_reader_result_problem <results.trx> <test name>
# Prints why the TRX results file does not show exactly one run of the named test that passed,
# or nothing when it does. "dotnet test" exits 0 when the test is skipped or the filter matches
# nothing, so this check, beside that exit code, decides whether the reader really ran. The file
# is parsed as XML, so a report cut off after a passing result is rejected rather than read.
describe_reader_result_problem() {
    python3 - "$1" "$2" <<'PY'
import os
import sys
import xml.etree.ElementTree as ElementTree

results_file, expected_test_name = sys.argv[1], sys.argv[2]
if not os.path.isfile(results_file):
    print("no test results file was written.")
    sys.exit()
try:
    root = ElementTree.parse(results_file).getroot()
except ElementTree.ParseError as error:
    print(f"the test results file is not complete XML: {error}.")
    sys.exit()

results = [element for element in root.iter() if element.tag.rsplit("}", 1)[-1] == "UnitTestResult"]
if len(results) != 1:
    print(f"expected exactly one test result, found {len(results)}; the filter must select only {expected_test_name}.")
    sys.exit()
test_name = results[0].get("testName", "")
if test_name != expected_test_name and not test_name.endswith("." + expected_test_name):
    print(f"the one test result is not {expected_test_name}.")
    sys.exit()
outcome = results[0].get("outcome")
if outcome != "Passed":
    print(f'{expected_test_name} did not pass: outcome="{outcome}".')
PY
}
