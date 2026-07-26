import { copyFile, mkdtemp, readFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { spawnSync } from "node:child_process";

const webRoot = resolve(import.meta.dirname, "..");
const schema = resolve(
  webRoot,
  "../DevBitsLab.CodeGraphExplorer.Api/openapi/DevBitsLab.CodeGraphExplorer.Api.json",
);
const committed = resolve(webRoot, "src/api/generated.ts");
const temporaryRoot = await mkdtemp(join(tmpdir(), "code-graph-openapi-"));
const generated = join(temporaryRoot, "generated.ts");
const temporarySchema = join(temporaryRoot, "desktop-api.json");

try {
  // Redocly currently percent-encodes non-ASCII absolute Windows paths before
  // passing them to fs. Copying the committed schema to an ASCII temp path
  // keeps the drift check reliable for this repository's Chinese root path.
  await copyFile(schema, temporarySchema);
  const cli = resolve(
    webRoot,
    "node_modules/openapi-typescript/bin/cli.js",
  );
  const result = spawnSync(
    process.execPath,
    [cli, temporarySchema, "-o", generated],
    {
    cwd: webRoot,
    encoding: "utf8",
    },
  );
  if (result.status !== 0) {
    process.stderr.write(result.stderr ?? result.error?.message ?? "");
    process.exit(result.status ?? 1);
  }

  const [expected, actual] = await Promise.all([
    readFile(generated, "utf8"),
    readFile(committed, "utf8"),
  ]);
  const normalizeNewlines = (value) => value.replaceAll("\r\n", "\n");
  if (normalizeNewlines(expected) !== normalizeNewlines(actual)) {
    process.stderr.write(
      "Generated API types are stale. Run `npm run generate:api` and commit the result.\n",
    );
    process.exit(1);
  }
} finally {
  await rm(temporaryRoot, { recursive: true, force: true });
}
