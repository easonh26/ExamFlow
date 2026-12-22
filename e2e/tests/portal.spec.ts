import { expect, test, type Page } from "@playwright/test";
import fs from "node:fs";
import path from "node:path";

import { screenshotDir, startHost, type TestHost } from "./support/host";

function trackPageErrors(page: Page): string[] {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  page.on("console", (message) => {
    if (message.type() === "error") {
      errors.push(message.text());
    }
  });
  return errors;
}

async function downloadButtonGeometry(page: Page) {
  return page.evaluate(() => {
    const button = document.querySelector<HTMLElement>(".download-btn");
    if (!button) {
      throw new Error("download button not found");
    }

    const style = getComputedStyle(button);
    const box = button.getBoundingClientRect();
    const range = document.createRange();
    range.selectNodeContents(button);
    const text = range.getBoundingClientRect();
    return {
      display: style.display,
      alignItems: style.alignItems,
      justifyContent: style.justifyContent,
      whiteSpace: style.whiteSpace,
      boxCenterX: box.left + box.width / 2,
      boxCenterY: box.top + box.height / 2,
      textCenterX: text.left + text.width / 2,
      textCenterY: text.top + text.height / 2,
      textWidth: text.width,
      textHeight: text.height,
      boxWidth: box.width,
      boxHeight: box.height
    };
  });
}

function expectCenteredDownload(geometry: Awaited<ReturnType<typeof downloadButtonGeometry>>) {
  expect(["inline-flex", "flex"]).toContain(geometry.display);
  expect(geometry.alignItems).toBe("center");
  expect(geometry.justifyContent).toBe("center");
  expect(geometry.whiteSpace).toBe("nowrap");
  expect(Math.abs(geometry.textCenterX - geometry.boxCenterX)).toBeLessThanOrEqual(1.5);
  expect(Math.abs(geometry.textCenterY - geometry.boxCenterY)).toBeLessThanOrEqual(1.5);
  expect(geometry.textWidth).toBeGreaterThan(0);
  expect(geometry.textHeight).toBeGreaterThan(0);
}

async function expectNoHorizontalOverflow(page: Page) {
  const dimensions = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    innerWidth: window.innerWidth,
    bodyScrollWidth: document.body.scrollWidth
  }));
  expect(dimensions.scrollWidth).toBeLessThanOrEqual(dimensions.innerWidth + 1);
  expect(dimensions.bodyScrollWidth).toBeLessThanOrEqual(dimensions.innerWidth + 1);
}

async function expectCtaBeforeFileControls(page: Page) {
  const layout = await page.evaluate(() => {
    const cta = document.querySelector<HTMLElement>(".upload-cta");
    const toolbar = document.querySelector<HTMLElement>(".toolbar");
    const list = document.querySelector<HTMLElement>("#file-list");
    if (!cta || !toolbar || !list) {
      throw new Error("home layout elements not found");
    }

    return {
      ctaTop: cta.getBoundingClientRect().top,
      ctaBottom: cta.getBoundingClientRect().bottom,
      ctaLeft: cta.getBoundingClientRect().left,
      ctaRight: cta.getBoundingClientRect().right,
      toolbarTop: toolbar.getBoundingClientRect().top,
      listTop: list.getBoundingClientRect().top,
      width: window.innerWidth
    };
  });

  expect(layout.ctaBottom).toBeLessThan(layout.toolbarTop);
  expect(layout.toolbarTop).toBeLessThanOrEqual(layout.listTop);
  expect(layout.ctaLeft).toBeGreaterThanOrEqual(0);
  expect(layout.ctaRight).toBeLessThanOrEqual(layout.width + 1);
}

test("home: prominent upload action, centered download buttons and working download", async ({ page }) => {
  const host = await startHost();
  try {
    host.writeShared("期中考試題.pdf", "%PDF-1.4 exam content");
    host.writeShared("說明/作答格式.docx", "docx");
    const errors = trackPageErrors(page);

    await page.goto(host.url);
    await expect(page.locator(".file-card")).toHaveCount(2);
    await expect(page.locator("html")).toHaveAttribute("lang", "zh-Hant");
    await expect(page.locator("h1")).toHaveText("考試入口");
    await expect(page.locator(".toolbar .upload-cta")).toHaveCount(0);
    await expect(page.locator(".toolbar a")).toHaveCount(0);
    await expect(page.locator(".upload-cta a.btn")).toBeVisible();
    await expect(page.locator(".upload-cta a.btn")).toHaveText("上傳答案");
    await expect(page.locator(".upload-cta a.btn")).toHaveAttribute("href", "/upload?lang=zh-Hant");

    await expectCtaBeforeFileControls(page);
    expectCenteredDownload(await downloadButtonGeometry(page));

    const rootCard = page.locator(".file-card", { hasText: "期中考試題.pdf" });
    await expect(rootCard.locator(".file-folder")).toHaveText("根目錄");
    const nestedCard = page.locator(".file-card", { hasText: "作答格式.docx" });
    await expect(nestedCard.locator(".file-folder")).toContainText("說明");

    const bodyText = await page.locator("body").innerText();
    expect(bodyText).not.toContain("內網");
    expect(bodyText).not.toContain("分發");
    expect(bodyText).not.toContain("QuizSys");
    expect(bodyText).not.toContain("ExamFlow");

    await page.evaluate(() => document.fonts.ready);
    await page.screenshot({ path: path.join(screenshotDir(), "home-desktop-zh.png"), fullPage: true });

    const [download] = await Promise.all([
      page.waitForEvent("download"),
      rootCard.locator(".download-btn").click()
    ]);
    expect(download.suggestedFilename()).toBe("期中考試題.pdf");
    const downloadedPath = await download.path();
    expect(fs.readFileSync(downloadedPath, "utf8")).toBe("%PDF-1.4 exam content");

    expect(errors).toEqual([]);
  } finally {
    await host.stop();
  }
});

test("home: responsive layout keeps CTA prominent and download label centered", async ({ page }) => {
  const host = await startHost();
  try {
    host.writeShared("期中考試題.pdf", "content");
    host.writeShared("第二份檔案_長檔名測試.docx", "content");
    const errors = trackPageErrors(page);

    for (const viewport of [
      { name: "desktop", width: 1280, height: 900 },
      { name: "mobile", width: 390, height: 844 }
    ]) {
      await page.setViewportSize({ width: viewport.width, height: viewport.height });
      await page.goto(host.url);
      await expect(page.locator(".file-card")).toHaveCount(2);

      await expectNoHorizontalOverflow(page);
      await expectCtaBeforeFileControls(page);
      expectCenteredDownload(await downloadButtonGeometry(page));

      const ctaBox = await page.locator(".upload-cta").boundingBox();
      expect(ctaBox).not.toBeNull();
      if (viewport.name === "mobile") {
        expect(ctaBox!.width).toBeGreaterThan(viewport.width * 0.75);
      } else {
        expect(ctaBox!.width).toBeLessThan(viewport.width * 0.5);
      }

      await page.evaluate(() => document.fonts.ready);
      await page.screenshot({
        path: path.join(screenshotDir(), `home-${viewport.name}-zh.png`),
        fullPage: true
      });
    }

    expect(errors).toEqual([]);
  } finally {
    await host.stop();
  }
});

test("language and branding: custom copy, theme colors and persistent language switch", async ({ page }) => {
  const host = await startHost({
    theme: { preset: "forest", primaryColor: "#0f766e" },
    zh: {
      brandName: "校園考試入口",
      logoMark: "校",
      eyebrow: "2026 FALL",
      title: "期中測驗入口",
      subtitle: "請選擇要下載的題目",
      noticeTitle: "重要公告",
      notice: "請攜帶學生證",
      footer: "{brand} · {host}"
    },
    en: {
      brandName: "Campus Exam",
      logoMark: "C",
      eyebrow: "FALL 2026",
      title: "Midterm Portal",
      subtitle: "Choose a file to download",
      noticeTitle: "Important",
      notice: "Bring your student ID",
      footer: "{brand} · {host}"
    }
  });

  try {
    host.writeShared("期中考試題.pdf", "content");
    const errors = trackPageErrors(page);

    await page.goto(host.url);
    await expect(page.locator("html")).toHaveAttribute("lang", "zh-Hant");
    await expect(page.locator(".brand-name")).toHaveText("校園考試入口");
    await expect(page.locator("h1")).toHaveText("期中測驗入口");
    await expect(page.locator(".eyebrow")).toHaveText("2026 FALL");
    await expect(page.locator(".notice")).toContainText("請攜帶學生證");
    await expect(page.locator(".site-footer")).toContainText("校園考試入口 · ");
    await expect(page.locator(".site-footer")).not.toContainText("{host}");
    await expect(page.locator(".lang-switch")).toHaveText("English");

    const zhStyles = await page.evaluate(() => {
      const root = getComputedStyle(document.documentElement);
      return {
        primary: root.getPropertyValue("--primary").trim(),
        background: root.getPropertyValue("--bg").trim(),
        bodyBackground: getComputedStyle(document.body).backgroundColor,
        buttonBackground: getComputedStyle(document.querySelector<HTMLElement>(".upload-cta .btn-primary")!).backgroundImage
      };
    });
    expect(zhStyles.primary).toBe("#0f766e");
    expect(zhStyles.background).toBe("#f3f8f3");
    expect(zhStyles.bodyBackground).toBe("rgb(243, 248, 243)");
    expect(zhStyles.buttonBackground).toContain("rgb(15, 118, 110)");

    await page.screenshot({ path: path.join(screenshotDir(), "home-desktop-zh-custom.png"), fullPage: true });

    await page.locator(".lang-switch").click();
    await page.waitForURL(/lang=en/);
    await expect(page.locator("html")).toHaveAttribute("lang", "en");
    await expect(page.locator(".brand-name")).toHaveText("Campus Exam");
    await expect(page.locator("h1")).toHaveText("Midterm Portal");
    await expect(page.locator(".eyebrow")).toHaveText("FALL 2026");
    await expect(page.locator(".notice")).toContainText("Bring your student ID");
    await expect(page.locator(".upload-cta .btn")).toHaveText("Submit answers");
    await expect(page.locator(".lang-switch")).toHaveText("中文");
    await expect(page.locator(".site-footer")).toContainText("Campus Exam · ");
    await expect(page.locator("body")).not.toContainText("內網");
    await expect(page.locator("body")).not.toContainText("分發");

    await page.goto(host.url + "/");
    await expect(page.locator("html")).toHaveAttribute("lang", "en");
    await expect(page.locator("h1")).toHaveText("Midterm Portal");

    await page.screenshot({ path: path.join(screenshotDir(), "home-desktop-en-custom.png"), fullPage: true });

    await page.setViewportSize({ width: 390, height: 844 });
    await expectNoHorizontalOverflow(page);
    await page.screenshot({ path: path.join(screenshotDir(), "home-mobile-en-custom.png"), fullPage: true });

    await page.locator(".lang-switch").click();
    await page.waitForURL(/lang=zh-Hant/);
    await expect(page.locator("html")).toHaveAttribute("lang", "zh-Hant");
    await expect(page.locator(".brand-name")).toHaveText("校園考試入口");

    expect(errors).toEqual([]);
  } finally {
    await host.stop();
  }
});

test("upload: configured fields, multiple files, filename rule and reset", async ({ page }) => {
  const host = await startHost({
    fields: {
      name: { enabled: true, required: true },
      studentId: { enabled: true, required: true },
      className: { enabled: true, required: true },
      department: { enabled: true, required: false },
      seatNo: { enabled: false, required: false }
    },
    allowMultiple: true,
    maxFiles: 2,
    fileNameRule: { enabled: true, template: "{className}_{name}" }
  });

  try {
    const errors = trackPageErrors(page);
    await page.goto(`${host.url}/upload`);

    await expect(page.locator("html")).toHaveAttribute("lang", "zh-Hant");
    await expect(page.locator("#field-name")).toBeVisible();
    await expect(page.locator("#field-studentId")).toBeVisible();
    await expect(page.locator("#field-className")).toBeVisible();
    await expect(page.locator("#field-department")).toBeVisible();
    await expect(page.locator("#field-seatNo")).toHaveCount(0);
    expect(await page.locator("#field-name").evaluate((element: HTMLInputElement) => element.required)).toBe(true);
    expect(await page.locator("#field-studentId").evaluate((element: HTMLInputElement) => element.required)).toBe(true);
    expect(await page.locator("#field-className").evaluate((element: HTMLInputElement) => element.required)).toBe(true);
    expect(await page.locator("#field-department").evaluate((element: HTMLInputElement) => element.required)).toBe(false);
    expect(await page.locator("#file-input").evaluate((element: HTMLInputElement) => element.multiple)).toBe(true);
    await expect(page.locator(".rule-box")).toContainText("班級_姓名");
    await expect(page.locator("#rule-example")).toBeHidden();

    await page.locator("#field-name").fill("王小明");
    await page.locator("#field-studentId").fill("112001");
    await page.locator("#field-className").fill("資工一");
    await page.locator("#field-department").fill("資工系");
    await expect(page.locator("#rule-example")).toBeVisible();
    await expect(page.locator("#rule-example")).toContainText("資工一_王小明.pdf");

    await page.locator("#file-input").setInputFiles({
      name: "answer.pdf",
      mimeType: "application/pdf",
      buffer: Buffer.from("%PDF-1.4 bad name")
    });
    await expect(page.locator(".file-pick")).toHaveCount(1);
    await expect(page.locator(".file-pick-status.bad")).toContainText("檔名不符合「班級_姓名」格式");
    await expect(page.locator("#selected-summary")).toContainText("已選擇 1 / 2 個檔案");

    await page.locator("#upload-button").click();
    await expect(page.locator("#upload-message")).toBeVisible();
    await expect(page.locator("#upload-message")).toContainText("「answer.pdf」不符合檔名規則「班級_姓名」");
    await expect(page.locator("#upload-message")).toContainText("資工一_王小明.pdf");
    expect(host.uploadFiles()).toEqual([]);

    await page.locator(".file-pick-remove").click();
    await expect(page.locator(".file-pick")).toHaveCount(0);
    await expect(page.locator("#upload-button")).toBeDisabled();

    await page.locator("#file-input").setInputFiles([
      { name: "資工一_王小明.pdf", mimeType: "application/pdf", buffer: Buffer.from("%PDF-1.4 first") },
      {
        name: "資工一_王小明.docx",
        mimeType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        buffer: Buffer.from("second answer")
      }
    ]);
    await expect(page.locator(".file-pick")).toHaveCount(2);
    await expect(page.locator(".file-pick-status.ok")).toHaveCount(2);
    await expect(page.locator("#selected-summary")).toContainText("已選擇 2 / 2 個檔案");

    await page.locator("#file-input").setInputFiles({
      name: "資工一_王小明.png",
      mimeType: "image/png",
      buffer: Buffer.from("third")
    });
    await expect(page.locator("#upload-message")).toContainText("最多只能上傳 2 個檔案");
    await expect(page.locator(".file-pick")).toHaveCount(2);

    await page.screenshot({ path: path.join(screenshotDir(), "upload-multi-zh.png"), fullPage: true });

    await page.locator("#upload-button").click();
    await expect(page.locator("#success-panel")).toBeVisible();
    await expect(page.locator("#saved-file-list li")).toHaveCount(2);
    await expect(page.locator("#saved-file-list")).toContainText("資工一_王小明.pdf");
    await expect(page.locator("#saved-file-list")).toContainText("資工一_王小明.docx");
    await expect(page.locator("#success-panel")).toContainText("上傳成功");
    await expect(page.locator("#success-panel")).toContainText("不會公開在網頁上");

    const saved = host.uploadFiles();
    expect(saved).toHaveLength(2);
    expect(saved.some((name) => name.endsWith("_資工一_王小明.pdf"))).toBe(true);
    expect(saved.some((name) => name.endsWith("_資工一_王小明.docx"))).toBe(true);
    expect(fs.readFileSync(path.join(host.uploadDir, saved[0]), "utf8").length).toBeGreaterThan(0);

    const manifest = JSON.parse(
      fs.readFileSync(path.join(host.uploadDir, ".quizsys", "submissions.json"), "utf8")
    );
    expect(manifest.submissions).toHaveLength(1);
    expect(manifest.submissions[0].fields).toEqual({
      name: "王小明",
      studentId: "112001",
      className: "資工一",
      department: "資工系"
    });
    expect(manifest.submissions[0].files).toHaveLength(2);

    await page.locator("#upload-again").click();
    await expect(page.locator("#upload-form")).toBeVisible();
    await expect(page.locator("#success-panel")).toBeHidden();
    await expect(page.locator("#field-name")).toHaveValue("");
    await expect(page.locator("#field-studentId")).toHaveValue("");
    await expect(page.locator(".file-pick")).toHaveCount(0);
    await expect(page.locator("#upload-button")).toBeDisabled();

    expect(errors).toEqual([]);
  } finally {
    await host.stop();
  }
});

test("upload: English single-file flow, required validation and error localization", async ({ page }) => {
  const host = await startHost();
  try {
    host.writeShared("exam.pdf", "content");
    const errors = trackPageErrors(page);

    await page.goto(`${host.url}/?lang=en`);
    await expect(page.locator("html")).toHaveAttribute("lang", "en");
    await page.locator(".upload-cta a.btn").click();
    await page.waitForURL(/\/upload\?lang=en/);
    await expect(page.locator("html")).toHaveAttribute("lang", "en");
    await expect(page.locator("h1")).toHaveText("Submit answers");
    await expect(page.locator("label[for=\"field-name\"]")).toContainText("Name");
    await expect(page.locator(".back-link")).toHaveText("← Back to files");
    await expect(page.locator(".lang-switch")).toHaveText("中文");
    expect(await page.locator("#file-input").evaluate((element: HTMLInputElement) => element.multiple)).toBe(false);
    await expect(page.locator(".rule-box")).toHaveCount(0);

    await page.locator("#field-name").fill("Alex");
    await page.locator("#file-input").setInputFiles({
      name: "a.pdf",
      mimeType: "application/pdf",
      buffer: Buffer.from("a")
    });
    await expect(page.locator(".file-pick")).toHaveCount(1);
    await expect(page.locator(".file-pick-name")).toHaveText("a.pdf");

    await page.locator("#file-input").setInputFiles({
      name: "answer.pdf",
      mimeType: "application/pdf",
      buffer: Buffer.from("%PDF-1.4 answer")
    });
    await expect(page.locator(".file-pick")).toHaveCount(1);
    await expect(page.locator(".file-pick-name")).toHaveText("answer.pdf");
    await expect(page.locator("#upload-button")).toBeEnabled();

    await page.locator("#field-name").fill("");
    await page.locator("#upload-button").click();
    await expect(page.locator("#field-name-error")).toHaveText("Please enter Name.");
    await expect(page.locator("#field-name")).toHaveAttribute("aria-invalid", "true");
    expect(host.uploadFiles()).toEqual([]);

    await page.locator("#field-name").fill("Alex");
    await expect(page.locator("#field-name-error")).toBeHidden();
    await page.screenshot({ path: path.join(screenshotDir(), "upload-single-en.png"), fullPage: true });

    await page.locator("#upload-button").click();
    await expect(page.locator("#success-panel")).toBeVisible();
    await expect(page.locator("#success-panel")).toContainText("Upload complete");
    await expect(page.locator("#success-panel")).toContainText("Saved files:");
    await expect(page.locator("#success-panel")).toContainText("not shown on this site");
    await expect(page.locator("#saved-file-list")).toContainText("answer.pdf");
    expect(host.uploadFiles()).toHaveLength(1);

    const manifest = JSON.parse(
      fs.readFileSync(path.join(host.uploadDir, ".quizsys", "submissions.json"), "utf8")
    );
    expect(manifest.submissions[0].fields).toEqual({ name: "Alex" });

    await page.locator("#upload-again").click();
    await expect(page.locator("#upload-form")).toBeVisible();
    await expect(page.locator("#field-name")).toHaveValue("");
    await expect(page.locator(".file-pick")).toHaveCount(0);
    await expect(page.locator("#upload-button")).toBeDisabled();

    expect(errors).toEqual([]);
  } finally {
    await host.stop();
  }
});
