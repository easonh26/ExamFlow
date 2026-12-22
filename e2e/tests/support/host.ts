import { spawn, type ChildProcessWithoutNullStreams } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import readline from "node:readline";

export type FieldKey = "name" | "studentId" | "seatNo" | "department" | "className";

export interface CopyOptions {
  brandName?: string;
  logoMark?: string;
  eyebrow?: string;
  title?: string;
  subtitle?: string;
  noticeTitle?: string;
  notice?: string;
  footer?: string;
}

export interface HostOptions {
  defaultLanguage?: "zh-Hant" | "en";
  theme?: { preset?: string; primaryColor?: string };
  zh?: CopyOptions;
  en?: CopyOptions;
  uploadOpen?: boolean;
  allowMultiple?: boolean;
  maxFiles?: number;
  maxUploadMB?: number;
  fields?: Partial<Record<FieldKey, { enabled: boolean; required: boolean }>>;
  fileNameRule?: { enabled: boolean; template: string };
}

export interface TestHost {
  dir: string;
  url: string;
  sharedDir: string;
  uploadDir: string;
  outputDir: string;
  settingsPath: string;
  writeShared(relativePath: string, content: string | Buffer): string;
  uploadFiles(): string[];
  stop(): Promise<void>;
}

const FIELD_ORDER: FieldKey[] = ["name", "studentId", "seatNo", "department", "className"];
const DEFAULT_FIELDS: Record<FieldKey, { enabled: boolean; required: boolean }> = {
  name: { enabled: true, required: true },
  studentId: { enabled: false, required: false },
  seatNo: { enabled: false, required: false },
  department: { enabled: false, required: false },
  className: { enabled: false, required: false }
};

const EMPTY_COPY: Required<CopyOptions> = {
  brandName: "",
  logoMark: "",
  eyebrow: "",
  title: "",
  subtitle: "",
  noticeTitle: "",
  notice: "",
  footer: ""
};

function buildCopy(overrides: CopyOptions | undefined): Required<CopyOptions> {
  return { ...EMPTY_COPY, ...(overrides ?? {}) };
}

function buildSettings(dir: string, options: HostOptions) {
  const uploadDir = path.join(dir, "uploads");
  const fields: Record<FieldKey, { enabled: boolean; required: boolean }> = {
    name: { ...DEFAULT_FIELDS.name },
    studentId: { ...DEFAULT_FIELDS.studentId },
    seatNo: { ...DEFAULT_FIELDS.seatNo },
    department: { ...DEFAULT_FIELDS.department },
    className: { ...DEFAULT_FIELDS.className }
  };
  for (const key of FIELD_ORDER) {
    const override = options.fields?.[key];
    if (override) {
      fields[key] = {
        enabled: override.enabled,
        required: override.enabled && override.required
      };
    }
  }

  return {
    sharedFolder: path.join(dir, "shared"),
    uploadFolder: uploadDir,
    port: 0,
    maxUploadMB: options.maxUploadMB ?? 100,
    autoStartServer: false,
    preventSleep: false,
    examSetup: {
      defaultLanguage: options.defaultLanguage ?? "zh-Hant",
      theme: {
        preset: options.theme?.preset ?? "ocean",
        primaryColor: options.theme?.primaryColor ?? ""
      },
      zhHant: buildCopy(options.zh),
      en: buildCopy(options.en),
      upload: {
        openOnStart: options.uploadOpen ?? true,
        allowMultipleFiles: options.allowMultiple ?? false,
        maxFilesPerSubmission: options.maxFiles ?? 5
      },
      fields: FIELD_ORDER.map((key) => ({
        key,
        enabled: fields[key].enabled,
        required: fields[key].required
      })),
      fileNameRule: {
        enabled: options.fileNameRule?.enabled ?? false,
        template: options.fileNameRule?.template ?? ""
      }
    }
  };
}

function devHostDll(): string {
  if (process.env.QUIZSYS_DEVHOST_DLL) {
    return process.env.QUIZSYS_DEVHOST_DLL;
  }

  return path.resolve(
    __dirname,
    "../../../tools/QuizSys.DevHost/bin/Debug/net10.0/QuizSys.DevHost.dll"
  );
}

export function screenshotDir(): string {
  const dir = path.resolve(__dirname, "../../screenshots");
  fs.mkdirSync(dir, { recursive: true });
  return dir;
}

export async function startHost(options: HostOptions = {}): Promise<TestHost> {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "quizsys-e2e-"));
  const sharedDir = path.join(dir, "shared");
  const uploadDir = path.join(dir, "uploads");
  const outputDir = path.join(dir, "output");
  fs.mkdirSync(sharedDir, { recursive: true });
  fs.mkdirSync(uploadDir, { recursive: true });
  fs.mkdirSync(outputDir, { recursive: true });

  const settingsPath = path.join(dir, "settings.json");
  fs.writeFileSync(settingsPath, JSON.stringify(buildSettings(dir, options), null, 2), "utf8");

  const child = spawn(
    "dotnet",
    [devHostDll(), "--settings", settingsPath, "--port", "0"],
    { stdio: ["ignore", "pipe", "pipe"] }
  );

  const url = await waitForReady(child, dir);

  return {
    dir,
    url,
    sharedDir,
    uploadDir,
    outputDir,
    settingsPath,
    writeShared(relativePath: string, content: string | Buffer): string {
      const target = path.join(sharedDir, relativePath);
      fs.mkdirSync(path.dirname(target), { recursive: true });
      fs.writeFileSync(target, content);
      return target;
    },
    uploadFiles(): string[] {
      return fs
        .readdirSync(uploadDir, { withFileTypes: true })
        .filter((entry) => entry.isFile() && !entry.name.endsWith(".part"))
        .map((entry) => entry.name)
        .sort();
    },
    async stop(): Promise<void> {
      await stopProcess(child);
      fs.rmSync(dir, { recursive: true, force: true });
    }
  };
}

function waitForReady(child: ChildProcessWithoutNullStreams, dir: string): Promise<string> {
  return new Promise((resolve, reject) => {
    let stderr = "";
    let settled = false;
    const timer = setTimeout(() => {
      if (!settled) {
        settled = true;
        child.kill("SIGKILL");
        reject(new Error(`DevHost did not start within 30s.\nDirectory: ${dir}\nSTDERR: ${stderr}`));
      }
    }, 30_000);

    const lines = readline.createInterface({ input: child.stdout });
    lines.on("line", (line) => {
      if (!settled && line.startsWith("READY ")) {
        settled = true;
        clearTimeout(timer);
        resolve(line.slice("READY ".length).trim());
      }
    });
    child.stderr.on("data", (chunk) => {
      stderr += chunk.toString();
    });
    child.on("error", (error) => {
      if (!settled) {
        settled = true;
        clearTimeout(timer);
        reject(error);
      }
    });
    child.on("exit", (code, signal) => {
      if (!settled) {
        settled = true;
        clearTimeout(timer);
        reject(new Error(`DevHost exited early (code=${code}, signal=${signal}).\n${stderr}`));
      }
    });
  });
}

function stopProcess(child: ChildProcessWithoutNullStreams): Promise<void> {
  if (child.exitCode !== null || child.signalCode !== null) {
    return Promise.resolve();
  }

  return new Promise((resolve) => {
    const timer = setTimeout(() => {
      child.kill("SIGKILL");
    }, 5_000);
    child.once("exit", () => {
      clearTimeout(timer);
      resolve();
    });
    child.kill("SIGTERM");
  });
}
