import type { StatusAnswer, VerbOutcome } from '../client/outcome';
import type { GpuView } from '../panel/view';
import { cleanupOf, type CleanupInput } from './cleanupPart';
import { figuresOf, figuresOfThisPc } from './figures';
import type { SideAlert, SideView } from './sideView';
import type { VolumesReading } from '../volumes/newestVolumes';

/** The side panel's view of the chosen machine: its figures, and the cleanup with its past. The long lists are on the Logs page. Pure. */

export interface SideInput extends Omit<CleanupInput, 'last'>, Pick<SideView, 'problem' | 'reminders' | 'actions' | 'old'> {
  /** The last answers of the machine, in place of a failure. */
  readonly shown: { readonly status: VerbOutcome | undefined; readonly preview: VerbOutcome | undefined };
  /** The newest reading of the Windows volumes; none for a server. */
  readonly volumes: VolumesReading | undefined;
  /** The graphics cards of this PC, whatever machine is chosen. */
  readonly gpu: GpuView;
}

/** No room for the card's name: it is in the details and on the button. */
function alertLine({ level, button }: GpuView['alerts'][number]): string {
  if (level === 'unknown') {
    return 'graphics card not checked';
  }

  return button === undefined ? 'graphics card does not work' : 'graphics card off';
}

function alertOf(alert: GpuView['alerts'][number]): SideAlert {
  const { level, button, line, fix, consequence, engine = '' } = alert;

  return { level, button, line: alertLine(alert), details: [line, fix, consequence, engine].filter((words) => words !== '') };
}

function statusAnswer(status: VerbOutcome | undefined): StatusAnswer | undefined {
  return status?.kind === 'answered' && status.answer.verb === 'status' ? status.answer : undefined;
}

export function buildSideView(input: SideInput): SideView {
  const { problem, reminders, actions, old, gpu, server, shown, totals, failed, volumes } = input;
  const status = statusAnswer(shown.status);
  const source = { server, status, preview: shown.preview, totals, failed, volumes };

  return {
    alerts: gpu.alerts.map(alertOf), problem, reminders, actions, old: status === undefined ? 'no' : old,
    figures: figuresOf(source), ofThisPc: figuresOfThisPc(source), cleanup: cleanupOf({ ...input, last: status }),
  };
}
