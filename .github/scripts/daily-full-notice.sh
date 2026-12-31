#!/usr/bin/env bash
# daily-full-notice.sh — the one issue a red daily run leaves behind.
#
#   OUTCOME=red|green RUN_URL=<run> SHA=<commit> GH_REPO=<owner/repo> daily-full-notice.sh
#
# red    opens "Daily full run failed", or points the open one at this run.
# green  closes it. Only an issue this workflow opened (creator github-actions[bot]) is ever touched.
set -euo pipefail

title='Daily full run failed'
open="$(gh api --paginate "repos/$GH_REPO/issues?state=open&creator=github-actions%5Bbot%5D&per_page=100" \
  --jq ".[] | select(.pull_request == null and .title == \"$title\") | .number")"

case "${OUTCOME:-}" in
  green)
    for number in $open; do
      gh issue close "$number" --comment "The daily full run passed: $RUN_URL (commit $SHA)."
    done
    ;;
  red)
    body="The daily full run failed: $RUN_URL (commit $SHA).

Pull requests run no test suites, so this run is what sees main between releases. Fix main; the next daily run that passes closes this issue."
    first="$(head -n 1 <<< "$open")"
    if [ -n "$first" ]; then
      gh issue edit "$first" --body "$body"
    else
      gh issue create --title "$title" --body "$body"
    fi
    ;;
  *)
    echo "daily-full-notice: OUTCOME must be red or green, not '${OUTCOME:-}'" >&2
    exit 2
    ;;
esac
