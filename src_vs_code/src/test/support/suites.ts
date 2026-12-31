import { test, type TestContext, type TestOptions } from 'node:test';

/**
 * The two suites, and the only two ways to declare a test (`eslint.config.mjs` bans node:test's own `test` elsewhere).
 * `critical` runs on every change, `additional` with the full run.
 * `WSL_CARE_SUITE` chooses: unset or `all` = both, else one name. A test that is not chosen is not registered at all.
 */
const SUITES = ['critical', 'additional'] as const;

type Suite = (typeof SUITES)[number];
type TestBody = (t: TestContext) => void | Promise<void>;
type Declare = (name: string, ...rest: [fn: TestBody] | [options: TestOptions, fn: TestBody]) => void;

function chosen(asked: string): readonly Suite[] {
  const suites = asked === 'all' ? SUITES : SUITES.filter((suite) => suite === asked);
  if (suites.length === 0) {
    throw new Error(`WSL_CARE_SUITE is "${asked}"; it must be all, ${SUITES.join(' or ')}`);
  }

  return suites;
}

const CHOSEN = chosen(process.env.WSL_CARE_SUITE ?? 'all');

function declare(suite: Suite): Declare {
  if (!CHOSEN.includes(suite)) {
    return () => undefined;
  }

  return (name, ...rest) => {
    const [options, fn] = rest.length === 1 ? [{}, rest[0]] : rest;
    void test(name, options, fn);
  };
}

export const critical = declare('critical');
export const additional = declare('additional');
