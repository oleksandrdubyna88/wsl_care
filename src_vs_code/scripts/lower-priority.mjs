// Lowers this process — and every worker it starts — through scripts/low-priority.mjs, the one implementation.
//
//   node --import ./scripts/lower-priority.mjs --test --test-concurrency=8
import { lowerOwnPriority } from "../../scripts/low-priority.mjs";

lowerOwnPriority();
