#!/usr/bin/env node
// Runs a command at lowered CPU priority — BelowNormal on Windows, nice 19 elsewhere — so a local build or test run does
// not take the workstation from the person using it. A process lowered before it spawns hands that priority to every
// child, so the whole tree is lowered. It never raises a priority, and under CI it lowers nothing.
//
//   node scripts/low-priority.mjs <command> [args...]      # the command's exit code and output
import { spawn } from "node:child_process";
import { realpathSync } from "node:fs";
import os from "node:os";
import { fileURLToPath } from "node:url";

const TARGET = process.platform === "win32" ? os.constants.priority.PRIORITY_BELOW_NORMAL : 19;

export function lowerOwnPriority(env = process.env) {
  const ci = String(env.CI ?? "").trim().toLowerCase();
  if (ci !== "" && ci !== "false" && ci !== "0") return;
  // A higher number is a LOWER priority on every platform (node maps the Windows classes onto the nice scale).
  if (os.getPriority(0) < TARGET) os.setPriority(0, TARGET);
}

function main([command, ...args]) {
  if (!command) {
    process.stderr.write("usage: node scripts/low-priority.mjs <command> [args...]\n");
    process.exit(2);
  }
  lowerOwnPriority();
  // Sharing a console (a terminal, and always on Windows), Ctrl+C and a hang-up reach the child by themselves: this
  // process only has to survive them, and passes on a SIGTERM, which is sent to it alone. Off a terminal on POSIX the
  // child gets a process group of its own and every signal goes to that whole group, so its tree ends with it.
  const shared = process.platform === "win32" || Boolean(process.stdin.isTTY);
  const child = spawn(command, args, { stdio: "inherit", detached: !shared });
  const forward = (signal) => () => {
    try { if (shared) child.kill(signal); else process.kill(-child.pid, signal); } catch { /* already gone */ }
  };
  const handlers = ["SIGINT", "SIGTERM", "SIGHUP"].map((signal) => [signal, shared && signal !== "SIGTERM" ? () => {} : forward(signal)]);
  for (const [signal, handler] of handlers) process.on(signal, handler);
  child.on("error", (error) => {
    process.stderr.write(`low-priority: ${command}: ${error.message}\n`);
    process.exit(127);
  });
  child.on("exit", (code, signal) => process.exit(code ?? 128 + (os.constants.signals[signal] ?? 0)));
}

if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  main(process.argv.slice(2));
}
