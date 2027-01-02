import * as vscode from 'vscode';

import { answerOf, sameTicks, tickedAfter, tickedFirst, type PickList, type PickRow } from './pickList';

/** A `PickList` in VS Code's own quick pick. It stays open when the window loses the focus, because such a list is read for a while. */

interface Item extends vscode.QuickPickItem {
  readonly id: string;
}

function itemOf(row: PickRow): Item {
  if (row.kind === 'heading') {
    return { id: '', label: row.label, kind: vscode.QuickPickItemKind.Separator };
  }

  return { id: row.id, label: row.label, ...(row.kind === 'line' ? { description: row.description } : {}), ...(row.detail === undefined ? {} : { detail: row.detail }) };
}

function opened(list: PickList): vscode.QuickPick<Item> {
  const pick = vscode.window.createQuickPick<Item>();
  Object.assign(pick, { title: list.title, placeholder: list.placeholder, canSelectMany: true, ignoreFocusOut: true, matchOnDescription: true, items: list.rows.map(itemOf) });

  return pick;
}

/** The ids of the lines that the person ticked and confirmed, or `undefined` when the list was closed. */
export function chooseFrom(list: PickList): Promise<readonly string[] | undefined> {
  const pick = opened(list);
  let ticked = tickedFirst(list);
  const show = (): void => { pick.selectedItems = pick.items.filter(({ id }) => ticked.has(id)); };
  show();

  return new Promise((resolve) => {
    pick.onDidChangeSelection((items) => {
      const now = new Set(items.map(({ id }) => id));
      if (sameTicks(now, ticked)) {
        return;
      }
      const next = tickedAfter(list, ticked, now);
      ticked = next.ticked;
      if (next.whole) {
        pick.value = '';
      }
      if (!sameTicks(now, ticked)) {
        show();
      }
    });
    pick.onDidAccept(() => { resolve(answerOf(list, ticked)); pick.hide(); });
    pick.onDidHide(() => { resolve(undefined); pick.dispose(); });
    pick.show();
  });
}
