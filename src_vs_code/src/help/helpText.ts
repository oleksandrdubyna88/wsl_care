import { articleIdOf, type ArticleId } from './catalog';

/**
 * The little markup of the help's texts, as data that the page turns into elements: a blank line between paragraphs, "- " for a list,
 * a block between ``` lines, **bold**, `code`, [an article](#id) and [a page](https://…). Pure.
 */

export type Span =
  | { readonly kind: 'text' | 'bold' | 'code'; readonly text: string }
  | { readonly kind: 'article'; readonly text: string; readonly to: ArticleId }
  | { readonly kind: 'page'; readonly text: string; readonly to: string };

export type Block =
  | { readonly kind: 'paragraph'; readonly spans: readonly Span[] }
  | { readonly kind: 'list'; readonly items: readonly (readonly Span[])[] }
  | { readonly kind: 'block'; readonly text: string };

const MARK = /\*\*(?<bold>.+?)\*\*|`(?<code>[^`]+)`|\[(?<text>[^\]]+)\]\((?<to>#[a-z-]+|https:\/\/[^)\s]+)\)/g;

function linkSpan(text: string, to: string): Span {
  const article = articleIdOf(to.slice(1));
  if (article !== undefined) {
    return { kind: 'article', text, to: article };
  }

  return to.startsWith('#') ? { kind: 'text', text } : { kind: 'page', text, to };
}

function marked({ bold, code, text, to }: Readonly<Record<string, string | undefined>>): Span {
  if (bold !== undefined) {
    return { kind: 'bold', text: bold };
  }

  return code === undefined ? linkSpan(String(text), String(to)) : { kind: 'code', text: code };
}

export function spansOf(text: string): readonly Span[] {
  const spans: Span[] = [];
  let from = 0;
  for (const found of text.matchAll(MARK)) {
    spans.push({ kind: 'text', text: text.slice(from, found.index) }, marked(found.groups ?? {}));
    from = found.index + found[0].length;
  }

  return [...spans, { kind: 'text' as const, text: text.slice(from) }].filter((span) => span.text !== '');
}

function listOf(lines: readonly string[]): Block {
  return { kind: 'list', items: lines.map((line) => spansOf(line.replace(/^- /, ''))) };
}

function blockOf(part: string): Block {
  const lines = part.split('\n');
  if (part.startsWith('```')) {
    return { kind: 'block', text: lines.slice(1, -1).join('\n') };
  }

  return lines.every((line) => line.startsWith('- ')) ? listOf(lines) : { kind: 'paragraph', spans: spansOf(lines.join(' ')) };
}

export function blocksOf(text: string): readonly Block[] {
  return text.split('\n\n').filter((part) => part !== '').map(blockOf);
}

function spoken(spans: readonly Span[]): string {
  return spans.map((span) => span.text).join('');
}

/** The text as a person reads it, without the marks: an asterisk of a command stays. */
export function plainText(text: string): string {
  return blocksOf(text).map((block) => {
    if (block.kind === 'block') {
      return block.text;
    }

    return block.kind === 'list' ? block.items.map(spoken).join(' ') : spoken(block.spans);
  }).join(' ');
}
