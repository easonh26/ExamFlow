(() => {
  "use strict";

  const messages = window.__PORTAL_I18N__ || {};
  const language = document.documentElement.lang || "zh-Hant";
  const locale = language === "en" ? "en-US" : "zh-TW";

  function t(key, vars) {
    let text = Object.prototype.hasOwnProperty.call(messages, key) ? messages[key] : key;
    if (vars) {
      text = text.replace(/\{([A-Za-z0-9_]+)\}/g, (match, name) =>
        Object.prototype.hasOwnProperty.call(vars, name) ? String(vars[name]) : match);
    }
    return text;
  }

  const listElement = document.getElementById("file-list");
  const summaryElement = document.getElementById("file-summary");
  const searchElement = document.getElementById("search");
  const emptyElement = document.getElementById("empty-state");
  const emptyTitle = document.getElementById("empty-title");
  const emptyDesc = document.getElementById("empty-desc");
  const errorElement = document.getElementById("error-banner");
  const refreshEmpty = document.getElementById("refresh-empty");
  const emptyIcon = emptyElement ? emptyElement.querySelector(".empty-icon") : null;

  if (!listElement || !summaryElement || !searchElement) {
    return;
  }

  let files = [];
  let loadError = "";
  let loading = false;

  function formatBytes(bytes) {
    if (!Number.isFinite(bytes) || bytes <= 0) {
      return "0 B";
    }

    const units = ["B", "KB", "MB", "GB"];
    const index = Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1);
    const value = bytes / Math.pow(1024, index);
    return `${value >= 10 || index === 0 ? value.toFixed(0) : value.toFixed(1)} ${units[index]}`;
  }

  function formatDate(value) {
    const date = new Date(value);
    if (Number.isNaN(date.getTime())) {
      return "";
    }

    return new Intl.DateTimeFormat(locale, {
      month: "2-digit",
      day: "2-digit",
      hour: "2-digit",
      minute: "2-digit"
    }).format(date);
  }

  function extensionOf(name) {
    const index = name.lastIndexOf(".");
    if (index < 0 || index === name.length - 1) {
      return "FILE";
    }
    return name.slice(index + 1).toUpperCase();
  }

  function iconClassOf(name) {
    const extension = extensionOf(name).toLowerCase();
    if (["pdf", "doc", "docx", "xls", "xlsx", "csv", "ppt", "pptx", "zip", "7z", "rar", "jpg", "jpeg", "png", "gif", "webp"].includes(extension)) {
      return `ext-${extension}`;
    }
    return "ext-file";
  }

  function hideEmpty() {
    emptyElement.hidden = true;
  }

  function showEmpty(title, description, summary, withRefresh) {
    emptyElement.hidden = false;
    emptyTitle.textContent = title;
    emptyDesc.textContent = description;
    summaryElement.textContent = summary;
    if (refreshEmpty) {
      refreshEmpty.hidden = !withRefresh;
    }
    if (emptyIcon) {
      emptyIcon.textContent = withRefresh ? "!" : "—";
    }
    listElement.setAttribute("aria-busy", "false");
  }

  function render() {
    const query = searchElement.value.trim().toLowerCase();
    const filtered = query
      ? files.filter((file) =>
          `${file.name} ${file.relativePath} ${file.folder}`.toLowerCase().includes(query))
      : files;

    listElement.replaceChildren();
    errorElement.hidden = !loadError;
    errorElement.textContent = loadError;

    if (loading) {
      hideEmpty();
      summaryElement.textContent = t("home.summaryLoading");
      listElement.setAttribute("aria-busy", "true");
      return;
    }

    if (!filtered.length) {
      if (loadError) {
        showEmpty(t("home.emptyErrorTitle"), t("home.emptyErrorDesc"), t("home.summaryError"), true);
      } else if (query) {
        showEmpty(t("home.emptyNoMatchTitle"), t("home.emptyNoMatchDesc"), t("home.summaryNoMatch", { query }), true);
      } else {
        showEmpty(t("home.emptyNoFilesTitle"), t("home.emptyNoFilesDesc"), t("home.summaryCount", { count: 0, size: formatBytes(0) }), true);
      }
      return;
    }

    hideEmpty();
    listElement.setAttribute("aria-busy", "false");

    const total = filtered.reduce((sum, file) => sum + (Number(file.sizeBytes) || 0), 0);
    summaryElement.textContent = query
      ? t("home.summarySearch", { count: filtered.length, size: formatBytes(total) })
      : t("home.summaryCount", { count: filtered.length, size: formatBytes(total) });

    const fragment = document.createDocumentFragment();

    for (const file of filtered) {
      const card = document.createElement("article");
      card.className = "file-card";

      const icon = document.createElement("span");
      icon.className = `file-icon ${iconClassOf(file.name)}`;
      icon.setAttribute("aria-hidden", "true");
      icon.textContent = extensionOf(file.name);

      const main = document.createElement("div");
      main.className = "file-main";

      const name = document.createElement("h3");
      name.className = "file-name";
      name.textContent = file.name;
      name.title = file.name;

      const folder = document.createElement("p");
      folder.className = "file-folder";
      folder.textContent = file.folder || t("common.rootFolder");

      main.append(name, folder);

      const side = document.createElement("div");
      side.className = "file-side";

      const meta = document.createElement("div");
      meta.className = "file-meta";

      const size = document.createElement("span");
      size.textContent = formatBytes(Number(file.sizeBytes) || 0);

      const modified = document.createElement("span");
      modified.textContent = formatDate(file.modifiedAt);

      meta.append(size, modified);

      const link = document.createElement("a");
      link.className = "download-btn";
      link.href = `/download/${encodeURIComponent(file.id)}`;
      link.textContent = t("home.download");
      link.setAttribute("aria-label", t("home.downloadAria", { file: file.name }));

      side.append(meta, link);
      card.append(icon, main, side);
      fragment.append(card);
    }

    listElement.append(fragment);
  }

  async function load() {
    loading = true;
    loadError = "";
    render();

    try {
      const response = await fetch(`/api/files?lang=${encodeURIComponent(language)}`, { cache: "no-store" });
      if (!response.ok) {
        throw new Error(`HTTP ${response.status}`);
      }

      const data = await response.json();
      files = Array.isArray(data.files) ? data.files : [];
      loadError = typeof data.error === "string" && data.error ? data.error : "";
    } catch {
      files = [];
      loadError = t("home.errorLoad");
    } finally {
      loading = false;
    }

    render();
  }

  searchElement.addEventListener("input", render);
  if (refreshEmpty) {
    refreshEmpty.addEventListener("click", load);
  }

  load();
})();
