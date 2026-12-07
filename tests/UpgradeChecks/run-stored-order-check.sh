#!/bin/sh
# Checks that orders saved by the .NET 6 app read back intact through the .NET 10 app on SQL Server.
#
# The .NET 6 writer (tests/UpgradeChecks/StoredOrderWriter.Net6) creates a database of its own,
# applies the migrations, saves orders with distinct products and records them in a manifest.
# The .NET 10 reader test (StoredOrderUpgradeCheck in tests/IntegrationTests) then loads those
# orders and compares every line with the manifest.
#
# Requires:
#   ESHOP_UPGRADE_CHECK_SERVER  connection string to the SQL Server, without a database name and
#                               with TrustServerCertificate=True (EF Core 10 needs it for a
#                               self-signed server certificate).
#   a .NET 6 runtime and the .NET 10 SDK.
#
# Exits 0 only when the named reader test ran and passed. "dotnet test" also exits 0 when the
# test is skipped or the filter matches nothing, so the script reads the results file instead.
# It drops only a database the writer proved it created (see the ownership marker in the writer).
set -eu

reader_test_name="StoredOrderUpgradeCheck.OrdersSavedByDotNet6ReadBackIntactOnSqlServer"
reader_test_filter="FullyQualifiedName=Microsoft.eShopWeb.IntegrationTests.UpgradeChecks.$reader_test_name"

repo_root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)
writer_project="$repo_root/tests/UpgradeChecks/StoredOrderWriter.Net6/StoredOrderWriter.Net6.csproj"
reader_project="$repo_root/tests/IntegrationTests/IntegrationTests.csproj"

not_run() {
    echo "NOT RUN: $1" >&2
    exit 2
}

if [ -z "${ESHOP_UPGRADE_CHECK_SERVER:-}" ]; then
    not_run "ESHOP_UPGRADE_CHECK_SERVER is not set."
fi
if ! dotnet --list-runtimes 2>/dev/null | grep -q '^Microsoft\.NETCore\.App 6\.'; then
    not_run "no .NET 6 runtime (Microsoft.NETCore.App 6.x) is installed, so the orders cannot be written under .NET 6."
fi

# A database name of its own keeps the check away from the app's catalog and identity databases.
database_name="eShopUpgradeCheck_$(od -An -N6 -tx1 /dev/urandom | tr -d ' \n')"
work_dir=$(mktemp -d)
manifest_path="$work_dir/manifest.json"

# SqlClient takes the last value of a repeated key, so this name wins over any in the server string.
ESHOP_UPGRADE_CHECK_CONNECTION="${ESHOP_UPGRADE_CHECK_SERVER%;};Initial Catalog=$database_name"
ESHOP_UPGRADE_CHECK_MANIFEST="$manifest_path"
ESHOP_UPGRADE_CHECK_REQUIRED=1
export ESHOP_UPGRADE_CHECK_CONNECTION ESHOP_UPGRADE_CHECK_MANIFEST ESHOP_UPGRADE_CHECK_REQUIRED

cleanup() {
    status=$?
    # The writer creates this marker only after CREATE DATABASE succeeded; without it the
    # database is not this run's, so nothing is dropped.
    if [ -f "$manifest_path.owned" ]; then
        if ! dotnet run --project "$writer_project" --configuration Release --no-build -- drop "$manifest_path"; then
            echo "Could not drop database '$database_name'." >&2
            [ "$status" -ne 0 ] || status=1
        fi
    fi
    rm -rf "$work_dir"
    exit "$status"
}
trap cleanup EXIT
trap 'exit 130' INT TERM

# Prints why the results file does not show exactly one run of the reader test that passed,
# or nothing when it does.
describe_reader_result_problem() {
    results_file=$1
    if [ ! -f "$results_file" ]; then
        echo "no test results file was written."
        return
    fi
    results=$(grep -o '<UnitTestResult [^>]*>' "$results_file" || true)
    result_count=$(printf '%s' "$results" | grep -c 'UnitTestResult' || true)
    if [ "$result_count" -ne 1 ]; then
        echo "expected exactly one test result, found $result_count; the filter must select only $reader_test_name."
        return
    fi
    case $results in
        *"$reader_test_name\""*) ;;
        *)
            echo "the one test result is not $reader_test_name."
            return
            ;;
    esac
    case $results in
        *'outcome="Passed"'*) ;;
        *)
            echo "$reader_test_name did not pass: $(printf '%s' "$results" | grep -o 'outcome="[^"]*"')."
            return
            ;;
    esac
}

echo "Writing orders under .NET 6 to database '$database_name'."
dotnet build "$writer_project" --configuration Release
dotnet run --project "$writer_project" --configuration Release --no-build -- write "$manifest_path"

echo "Reading orders under .NET 10."
results_file="$work_dir/reader-results.trx"
# The results file, not this exit code, decides the outcome; it is checked below either way.
dotnet test "$reader_project" --configuration Release \
    --filter "$reader_test_filter" \
    --logger "trx;LogFileName=$(basename "$results_file")" \
    --results-directory "$work_dir" || true

problem=$(describe_reader_result_problem "$results_file")
if [ -n "$problem" ]; then
    echo "Stored order upgrade check FAILED: $problem" >&2
    exit 1
fi
echo "Stored order upgrade check passed: $reader_test_name ran once on SQL Server and passed."
