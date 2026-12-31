/**
 * A `node --test` reporter for `run-tests.mjs`: how many tests were executed and how many were skipped, as one JSON line.
 * A file that registers no test is reported by node as one passing test named by its path; it is no test, so it is left out.
 */
export default async function* countReporter(events) {
  let executed = 0;
  let skipped = 0;
  for await (const { type, data } of events) {
    if ((type !== 'test:pass' && type !== 'test:fail') || data.details?.type === 'suite' || data.name.endsWith('.test.js')) {
      continue;
    }
    if (data.skip === undefined) {
      executed += 1;
    } else {
      skipped += 1;
    }
  }
  yield JSON.stringify({ executed, skipped });
}
