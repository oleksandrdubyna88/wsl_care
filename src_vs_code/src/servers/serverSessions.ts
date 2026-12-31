import type { ServersHost } from './serversHost';
import { ServerSession, type SessionOptions } from './serverSession';
import type { SshAlias } from './sshHosts';

/** One {@link ServerSession} for each server of the setting: made when it enters the setting, ended when it leaves it. */
export class ServerSessions {
  private sessions: ReadonlyMap<SshAlias, { readonly session: ServerSession; readonly stop: () => void }> = new Map();
  private readonly listeners = new Set<() => void>();
  private started = false;
  private following = false;
  private readonly unsubscribe: () => void;

  constructor(private readonly servers: Pick<ServersHost, 'view' | 'onChange'>, private readonly options: SessionOptions) {
    this.unsubscribe = servers.onChange(() => { this.following = true; try { this.follow(); } finally { this.following = false; } });
    this.follow();
  }

  of(alias: SshAlias): ServerSession | undefined {
    return this.sessions.get(alias)?.session;
  }

  /** Also for the servers that enter the setting later. */
  start(): void {
    this.started = true;
    this.sessions.forEach(({ session }) => { session.start(); });
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);

    return () => { this.listeners.delete(listener); };
  }

  dispose(): void {
    this.unsubscribe();
    this.sessions.forEach((entry) => { end(entry); });
    this.listeners.clear();
  }

  private follow(): void {
    const states = this.servers.view();
    const kept = new Set(states.map((state) => state.alias));
    [...this.sessions].filter(([alias]) => !kept.has(alias)).forEach(([, entry]) => { end(entry); });
    this.sessions = new Map(states.map((state) => [state.alias, this.sessions.get(state.alias) ?? this.made(state.alias)]));
    states.forEach((state) => { this.of(state.alias)?.take(state); });
  }

  private made(alias: SshAlias): { readonly session: ServerSession; readonly stop: () => void } {
    const session = new ServerSession(alias, this.options);
    if (this.started) {
      session.start();
    }

    return { session, stop: session.onChange(() => { this.tell(); }) };
  }

  /** Not while a change of the servers is taken over: the pages hear of that one from the servers' host. */
  private tell(): void {
    if (!this.following) {
      this.listeners.forEach((listener) => { listener(); });
    }
  }
}

function end(entry: { readonly session: ServerSession; readonly stop: () => void }): void {
  entry.stop();
  entry.session.dispose();
}
