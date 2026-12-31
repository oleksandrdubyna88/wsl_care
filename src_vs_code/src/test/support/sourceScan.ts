import * as ts from 'typescript';

/**
 * Every string a source spells — string literals, template literals without substitutions, and each template part — read by
 * the TypeScript compiler's own parser, so a comment that mentions a path is not a finding.
 */
export function stringLiteralsOf(text: string, kind: ts.ScriptKind = ts.ScriptKind.TS): string[] {
  const found: string[] = [];
  const visit = (node: ts.Node): void => {
    if (ts.isStringLiteralLike(node) || ts.isTemplateHead(node) || ts.isTemplateMiddle(node) || ts.isTemplateTail(node)) {
      found.push(node.text);
    }
    ts.forEachChild(node, visit);
  };
  visit(ts.createSourceFile('scan.ts', text, ts.ScriptTarget.ES2022, true, kind));

  return found;
}
