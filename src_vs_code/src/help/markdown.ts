import { ARTICLE_IDS, GROUPS, type ArticleId, type GroupId, type HelpCase, type HelpTexts } from './catalog';

/** The help as Markdown: for a question to an AI assistant, and docs/help.md of the repository. Pure. */

function caseLines({ see, why, act }: HelpCase, { words }: HelpTexts): string {
  return `- **${words.see}** ${see}\n  - **${words.cause}** ${why}\n  - **${words.act}** ${act}`;
}

function part(title: string, text: string): readonly string[] {
  return text === '' ? [] : [`### ${title}`, text];
}

export function articleMarkdown(id: ArticleId, texts: HelpTexts): string {
  const { words } = texts;
  const body = texts.articles[id];
  const cases = body.cases.map((one) => caseLines(one, texts)).join('\n');

  return [
    `## ${body.title}`, body.what, ...part(words.why, body.why), ...part(words.setup, body.setup), ...part(words.use, body.use), ...part(words.cases, cases),
  ].join('\n\n');
}

function groupMarkdown(group: GroupId, texts: HelpTexts): string {
  return [`# ${texts.groups[group]}`, ...GROUPS[group].map((id) => articleMarkdown(id, texts))].join('\n\n');
}

/** Every article. Links between articles name the article, for the anchors of the page do not exist here. */
export function helpMarkdown(texts: HelpTexts): string {
  const text = (Object.keys(GROUPS) as GroupId[]).map((group) => groupMarkdown(group, texts)).join('\n\n');

  return ARTICLE_IDS.reduce((all, id) => all.replaceAll(`](#${id})`, `](#${anchorOf(texts.articles[id].title)})`), text);
}

/** docs/help.md: the same with a list of the articles first. */
export function helpDocument(texts: HelpTexts): string {
  const list = ARTICLE_IDS.map((id) => `- [${texts.articles[id].title}](#${anchorOf(texts.articles[id].title)})`).join('\n');

  return `<!-- Written by src_vs_code/scripts/help-doc.mjs from src_vs_code/media/help/en.json. -->\n\n${list}\n\n${helpMarkdown(texts)}\n`;
}

/** The anchor that GitHub gives a heading. */
function anchorOf(title: string): string {
  return title.toLowerCase().replace(/[^\p{L}\p{N}\s_-]/gu, '').replace(/\s/g, '-');
}
