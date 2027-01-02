/**
 * What changes in one turn of the event loop reaches a page as ONE message, `{ type: 'together', posts }`. One choice of a machine
 * changes the switch, the figures and the cleanup, each with a listener of its own: sent one by one, the page was drawn eight times,
 * and for a moment it showed the name of one machine above the figures of another one.
 *
 * A view is built when it is sent, so all of one message are of the same moment.
 */
export class JoinedPosts {
  private posts: ReadonlyMap<string, () => unknown> = new Map();
  private waiting: NodeJS.Immediate | undefined;

  constructor(private readonly send: (message: unknown) => void) {}

  /** The newest view of a type replaces one that still waits. */
  put(type: string, view: () => unknown): void {
    this.posts = new Map([...this.posts, [type, view]]);
    this.waiting ??= setImmediate(() => { this.flush(); });
  }

  dispose(): void {
    clearImmediate(this.waiting);
    this.waiting = undefined;
    this.posts = new Map();
  }

  private flush(): void {
    // Emptied first: a view that can not be built must not hold back the later ones.
    const waiting = [...this.posts];
    this.dispose();
    this.send({ type: 'together', posts: waiting.map(([type, view]) => ({ type, view: view() })) });
  }
}
