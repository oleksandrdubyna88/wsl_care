#!/usr/bin/env bash
# run-daemon-suite.sh critical|additional [.exe] — one suite of the three daemon test programs, built in Release.
#
# Each program selects by its mark ([Critical] / [Additional]). A program that finds no test of the suite exits 8, which is
# a failure here: a filter that stopped matching must not look green. All three run, so one red run names every failure.
set -uo pipefail

suite="${1:-}"
exe="${2:-}"
case "$suite" in
  critical | additional) ;;
  *)
    echo "run-daemon-suite.sh: the suite is critical or additional, not '$suite'" >&2
    exit 2
    ;;
esac

failed=0
for project in WslCare.Core.Tests WslCare.Cli.Tests WslCare.Scenarios; do
  echo "::group::$project · $suite"
  "./src_daemon/tests/$project/bin/Release/net10.0/$project$exe" --filter-trait "suite=$suite"
  status=$?
  echo "::endgroup::"
  if [ "$status" -ne 0 ]; then
    echo "::error::$project · $suite ended with exit code $status"
    failed=1
  fi
done
exit "$failed"
