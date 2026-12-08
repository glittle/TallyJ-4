#!/usr/bin/env node
/**
 * Writes build-info.json for one half of a build.
 *
 * Usage: node scripts/deployment/stamp-build-info.mjs <backend|frontend>
 *
 * BUILD_SOURCEVERSION  Azure DevOps Build.SourceVersion (commit SHA)
 * BUILD_BUILDNUMBER    Azure DevOps Build.BuildNumber
 *
 * A missing value is the string "unknown". buildTime is the current UTC time.
 * The script reads no secrets and writes only these four fields.
 *
 * backend  writes the repo-root file (published next to Backend.dll).
 * frontend writes that file and frontend/public/build-info.json, which Vite
 * copies to dist and the combined site serves from wwwroot. The API fills
 * frontendBuildNumber from that wwwroot copy.
 */

import { writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const role = process.argv[2];
if (role !== "backend" && role !== "frontend") {
  console.error("Usage: node scripts/deployment/stamp-build-info.mjs <backend|frontend>");
  process.exit(1);
}

const unknown = "unknown";
const commit = (process.env.BUILD_SOURCEVERSION || "").trim() || unknown;
const buildNumber = (process.env.BUILD_BUILDNUMBER || "").trim() || unknown;

const info = {
  commit,
  buildTime: new Date().toISOString(),
  backendBuildNumber: role === "backend" ? buildNumber : unknown,
  frontendBuildNumber: role === "frontend" ? buildNumber : unknown,
};

const root = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const json = `${JSON.stringify(info, null, 2)}\n`;
writeFileSync(join(root, "build-info.json"), json);
if (role === "frontend") {
  writeFileSync(join(root, "frontend", "public", "build-info.json"), json);
}

console.log(`Stamped ${role} build identity (commit ${commit})`);
