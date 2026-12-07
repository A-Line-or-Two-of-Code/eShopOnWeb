#!/bin/sh
# Checks that orders saved by the .NET 6 app read back intact through the .NET 10 app on SQL Server.
#
# The .NET 6 writer (tests/UpgradeChecks/StoredOrderWriter.Net6) creates a database of its own,
# applies the migrations, saves orders with distinct products and records them in a manifest.
# The .NET 10 reader test (StoredOrderUpgradeCheck in tests/IntegrationTests) then loads those
# orders and compares every line with the manifest.
#
# Requires:
#   ESHOP_UPGRADE_CHECK_SERVER  connection string to the SQL Server, without a database name.
#                               EF Core 10 validates the server certificate, so a throwaway local
#                               container with a self-signed certificate needs
#                               TrustServerCertificate=True; keep validation on for a server
#                               whose certificate is trusted.
#   a .NET 6 runtime, the .NET 10 SDK and python3 (to parse the test results file).
#
# Exits 0 only when "dotnet test" succeeded and reader-result-check.sh reads, from the complete
# test results file, that the named reader test ran once and passed.
# It drops only a database the writer proved it created (see the ownership marker in the writer).
set -eu

reader_test_name="StoredOrderUpgradeCheck.OrdersSavedByDotNet6ReadBackIntactOnSqlServer"
reader_test_filter="FullyQualifiedName=Microsoft.eShopWeb.IntegrationTests.UpgradeChecks.$reader_test_name"

repo_root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)
writer_project="$repo_root/tests/UpgradeChecks/StoredOrderWriter.Net6/StoredOrderWriter.Net6.csproj"
reader_project="$repo_root/tests/IntegrationTests/IntegrationTests.csproj"
. "$repo_root/tests/UpgradeChecks/reader-result-check.sh"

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
if ! command -v python3 >/dev/null 2>&1; then
    not_run "python3 is not installed, so the test results file cannot be checked."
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
            # The marker is what lets a later drop prove ownership, so it is kept for a retry.
            echo "Could not drop database '$database_name'. Its ownership marker is kept at $manifest_path.owned; retry with: dotnet run --project $writer_project -- drop $manifest_path" >&2
            [ "$status" -ne 0 ] || status=1
            exit "$status"
        fi
    fi
    rm -rf "$work_dir"
    exit "$status"
}
trap cleanup EXIT
trap 'exit 130' INT TERM

echo "Writing orders under .NET 6 to database '$database_name'."
dotnet build "$writer_project" --configuration Release
dotnet run --project "$writer_project" --configuration Release --no-build -- write "$manifest_path"

echo "Reading orders under .NET 10."
results_file="$work_dir/reader-results.trx"
reader_status=0
dotnet test "$reader_project" --configuration Release \
    --filter "$reader_test_filter" \
    --logger "trx;LogFileName=$(basename "$results_file")" \
    --results-directory "$work_dir" || reader_status=$?

# "dotnet test" also exits 0 for a skip or an empty filter, so the results file is checked too.
problem=$(describe_reader_result_problem "$results_file" "$reader_test_name")
if [ "$reader_status" -ne 0 ]; then
    problem="dotnet test exited with status $reader_status. ${problem}"
fi
if [ -n "$problem" ]; then
    echo "Stored order upgrade check FAILED: $problem" >&2
    exit 1
fi
echo "Stored order upgrade check passed: $reader_test_name ran once on SQL Server and passed."
