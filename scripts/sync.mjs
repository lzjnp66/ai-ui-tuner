import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(__dirname, "..");
const src = path.join(root, "core", "ai-ui-tuner.js");
const dst = path.join(root, "extension", "ai-ui-tuner.js");

const content = fs.readFileSync(src);
fs.writeFileSync(dst, content);

const shaSrc = crypto.createHash("sha256").update(fs.readFileSync(src)).digest("hex");
const shaDst = crypto.createHash("sha256").update(fs.readFileSync(dst)).digest("hex");

if (shaSrc !== shaDst) {
  throw new Error(`Sync hash mismatch: ${shaSrc} !== ${shaDst}`);
}

console.log(`Synced core/ai-ui-tuner.js -> extension/ai-ui-tuner.js (sha256=${shaSrc.slice(0, 12)}, bytes=${content.length})`);
