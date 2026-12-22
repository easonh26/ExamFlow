(() => {
  "use strict";

  const messages = window.__PORTAL_I18N__ || {};
  const language = document.documentElement.lang || "zh-Hant";

  function t(key, vars) {
    let text = Object.prototype.hasOwnProperty.call(messages, key) ? messages[key] : key;
    if (vars) {
      text = text.replace(/\{([A-Za-z0-9_]+)\}/g, (match, name) =>
        Object.prototype.hasOwnProperty.call(vars, name) ? String(vars[name]) : match);
    }
    return text;
  }

  const form = document.getElementById("upload-form");
  if (!form) {
    return;
  }

  const tokenInput = document.getElementById("token");
  const fileInput = document.getElementById("file-input");
  const dropzone = document.getElementById("dropzone");
  const selectedFilesBox = document.getElementById("selected-files");
  const selectedSummary = document.getElementById("selected-summary");
  const fileList = document.getElementById("file-list");
  const progressWrap = document.getElementById("progress-wrap");
  const progressBar = document.getElementById("progress-bar");
  const progressFill = document.getElementById("progress-fill");
  const progressText = document.getElementById("progress-text");
  const messageElement = document.getElementById("upload-message");
  const uploadButton = document.getElementById("upload-button");
  const cancelButton = document.getElementById("cancel-upload");
  const successPanel = document.getElementById("success-panel");
  const savedFileList = document.getElementById("saved-file-list");
  const uploadAgain = document.getElementById("upload-again");
  const ruleExample = document.getElementById("rule-example");

  const maxMb = Math.max(1, Number(form.dataset.maxMb || "100"));
  const maxBytes = maxMb * 1024 * 1024;
  const allowMultiple = form.dataset.allowMultiple === "true";
  const maxFiles = allowMultiple ? Math.max(2, Number(form.dataset.maxFiles || "5")) : 1;
  const accepted = (form.dataset.accepted || "")
    .split(",")
    .map((item) => item.trim().toLowerCase())
    .filter(Boolean);
  const ruleEnabled = form.dataset.ruleEnabled === "true";
  const ruleTemplate = ruleEnabled ? (form.dataset.ruleTemplate || "") : "";
  const ruleSegments = ruleEnabled ? parseRuleTemplate(ruleTemplate) : [];
  const acceptedLabel = t("upload.acceptedTypes");

  const fieldControls = Array.from(form.querySelectorAll("input[data-field-key]")).map((input) => ({
    input,
    key: input.dataset.fieldKey,
    maxLength: Number(input.dataset.maxLength || "40"),
    required: input.required,
    errorElement: document.getElementById(`${input.id}-error`),
    label: t(`field.${input.dataset.fieldKey}`)
  }));

  let selectedFiles = [];
  let uploading = false;
  let request = null;

  function formatBytes(bytes) {
    if (!Number.isFinite(bytes) || bytes <= 0) {
      return "0 B";
    }
    const units = ["B", "KB", "MB", "GB"];
    const index = Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1);
    const value = bytes / Math.pow(1024, index);
    return `${value >= 10 || index === 0 ? value.toFixed(0) : value.toFixed(1)} ${units[index]}`;
  }

  function showMessage(text) {
    messageElement.hidden = false;
    messageElement.textContent = text;
    messageElement.classList.remove("success");
  }

  function clearMessage() {
    messageElement.hidden = true;
    messageElement.textContent = "";
    messageElement.classList.remove("success");
  }

  function setProgress(percent) {
    const value = Math.max(0, Math.min(100, Math.round(percent)));
    progressFill.style.width = `${value}%`;
    progressBar.setAttribute("aria-valuenow", String(value));
    progressText.textContent = value >= 100 ? t("upload.finishing") : t("upload.progress", { percent: value });
  }

  function setBusy(value) {
    uploading = value;
    uploadButton.disabled = value || selectedFiles.length === 0;
    uploadButton.textContent = value ? t("upload.uploading") : t("upload.start");
    cancelButton.hidden = !value;
    dropzone.classList.toggle("disabled", value);
    dropzone.setAttribute("aria-disabled", value ? "true" : "false");
    progressWrap.hidden = !value;
    for (const control of fieldControls) {
      control.input.disabled = value;
    }
    renderFiles();
  }

  function extensionOf(fileName) {
    const dot = fileName.lastIndexOf(".");
    return dot > 0 ? fileName.slice(dot).toLowerCase() : "";
  }

  function stemOf(fileName) {
    const dot = fileName.lastIndexOf(".");
    return dot > 0 ? fileName.slice(0, dot) : fileName;
  }

  function validateBasics(file) {
    if (!file) {
      return t("js.chooseFile");
    }

    if (file.size <= 0) {
      return t("js.fileEmpty", { file: file.name });
    }

    if (file.size > maxBytes) {
      return t("js.fileTooLarge", { file: file.name, max: maxMb });
    }

    const extension = extensionOf(file.name);
    if (!extension || (accepted.length && !accepted.includes(extension))) {
      return t("js.unsupportedType", { file: file.name, types: acceptedLabel });
    }

    return "";
  }

  function readFieldValue(key) {
    const control = fieldControls.find((item) => item.key === key);
    return control ? control.input.value.trim() : "";
  }

  function readFields() {
    const values = {};
    for (const control of fieldControls) {
      values[control.key] = control.input.value.trim();
    }
    return values;
  }

  function parseRuleTemplate(template) {
    const segments = [];
    let literal = "";
    let index = 0;

    function flushLiteral() {
      if (literal.length > 0) {
        segments.push({ kind: "literal", text: literal });
        literal = "";
      }
    }

    while (index < template.length) {
      const char = template[index];
      if (char === "{") {
        const close = template.indexOf("}", index + 1);
        if (close < 0) {
          literal += char;
          index++;
        } else {
          flushLiteral();
          segments.push({ kind: "field", key: template.slice(index + 1, close) });
          index = close + 1;
        }
      } else if (char === "*") {
        flushLiteral();
        segments.push({ kind: "wildcard" });
        index++;
      } else {
        literal += char;
        index++;
      }
    }

    flushLiteral();
    return segments;
  }

  function normalizeText(value) {
    return String(value || "")
      .normalize("NFKC")
      .trim()
      .replace(/\s+/g, " ")
      .toLowerCase();
  }

  function describePattern(template) {
    return String(template || "").replace(/\{([A-Za-z0-9_]+)\}/g, (match, key) =>
      Object.prototype.hasOwnProperty.call(messages, `field.${key}`) ? messages[`field.${key}`] : match);
  }

  function ruleFieldKeys() {
    return ruleSegments.filter((segment) => segment.kind === "field").map((segment) => segment.key);
  }

  function ruleReferencedFieldsFilled() {
    return ruleFieldKeys().every((key) => readFieldValue(key).length > 0);
  }

  function matchesWildcardParts(parts, text) {
    if (parts.length === 1) {
      return parts[0] === text;
    }

    const first = parts[0];
    const last = parts[parts.length - 1];
    if (!text.startsWith(first) || !text.endsWith(last)) {
      return false;
    }

    let position = first.length;
    const limit = text.length - last.length;
    if (position > limit) {
      return false;
    }

    for (let index = 1; index < parts.length - 1; index++) {
      const part = parts[index];
      if (!part) {
        continue;
      }
      const found = text.indexOf(part, position);
      if (found < 0 || found + part.length > limit) {
        return false;
      }
      position = found + part.length;
    }

    return position <= limit;
  }

  function matchesRule(file) {
    if (!ruleEnabled) {
      return true;
    }

    let pattern = "";
    let hasWildcard = false;
    for (const segment of ruleSegments) {
      if (segment.kind === "literal") {
        pattern += segment.text;
      } else if (segment.kind === "field") {
        const raw = readFieldValue(segment.key);
        if (!raw) {
          return false;
        }
        pattern += normalizeText(raw);
      } else {
        pattern += "\u0000";
        hasWildcard = true;
      }
    }

    pattern = normalizeText(pattern);
    const text = normalizeText(stemOf(file.name));
    if (!hasWildcard) {
      return pattern === text;
    }

    return matchesWildcardParts(pattern.split("\u0000"), text);
  }

  function buildExample(file) {
    if (!ruleEnabled || !file) {
      return "";
    }

    let stem = "";
    for (const segment of ruleSegments) {
      if (segment.kind === "literal") {
        stem += segment.text;
      } else if (segment.kind === "field") {
        const raw = readFieldValue(segment.key);
        if (!raw) {
          return "";
        }
        stem += raw;
      }
    }

    stem = stem
      .replace(/[\u0000-\u001F\u007F-\u009F<>:"/\\|?*]/g, "_")
      .trim()
      .replace(/[. ]+$/g, "");
    if (!stem) {
      stem = "file";
    }

    const dot = file.name.lastIndexOf(".");
    let extension = dot >= 0 ? file.name.slice(dot) : "";
    extension = extension.replace(/[\u0000-\u001F\u007F-\u009F<>:"/\\|?*]/g, "_");
    return stem + extension;
  }

  function updateRuleExample() {
    if (!ruleExample) {
      return;
    }

    if (!ruleEnabled || !ruleReferencedFieldsFilled()) {
      ruleExample.hidden = true;
      ruleExample.textContent = "";
      return;
    }

    const firstFile = selectedFiles[0] || { name: ".pdf" };
    const example = buildExample(firstFile);
    ruleExample.hidden = !example;
    ruleExample.textContent = example ? t("upload.ruleExample", { example }) : "";
  }

  function clearFieldError(control) {
    control.input.removeAttribute("aria-invalid");
    if (control.errorElement) {
      control.errorElement.hidden = true;
      control.errorElement.textContent = "";
    }
  }

  function showFieldError(control, text) {
    control.input.setAttribute("aria-invalid", "true");
    if (control.errorElement) {
      control.errorElement.hidden = false;
      control.errorElement.textContent = text;
    }
  }

  function validFieldValue(control) {
    const value = control.input.value.trim();
    if (control.required && !value) {
      return t("js.fieldRequired", { field: control.label });
    }
    if (value.length > control.maxLength) {
      return t("js.fieldTooLong", { field: control.label, max: control.maxLength });
    }
    if (/[\u0000-\u001F\u007F-\u009F\u2028\u2029]/.test(value)) {
      return t("js.fieldInvalid", { field: control.label });
    }
    return "";
  }

  function validateFields() {
    let firstInvalid = null;
    for (const control of fieldControls) {
      const error = validFieldValue(control);
      if (error) {
        showFieldError(control, error);
        if (!firstInvalid) {
          firstInvalid = control.input;
        }
      } else {
        clearFieldError(control);
      }
    }

    if (firstInvalid) {
      firstInvalid.focus();
      return false;
    }
    return true;
  }

  function renderFiles() {
    selectedFilesBox.hidden = selectedFiles.length === 0;
    if (selectedFiles.length === 0) {
      fileList.replaceChildren();
      selectedSummary.hidden = true;
      selectedSummary.textContent = "";
      uploadButton.disabled = uploading || !selectedFiles.length;
      updateRuleExample();
      return;
    }

    if (allowMultiple) {
      const total = selectedFiles.reduce((sum, file) => sum + file.size, 0);
      selectedSummary.hidden = false;
      selectedSummary.textContent = t("upload.selectedSummary", {
        count: selectedFiles.length,
        maxFiles,
        size: formatBytes(total)
      });
    } else {
      selectedSummary.hidden = true;
      selectedSummary.textContent = "";
    }

    const pattern = describePattern(ruleTemplate);
    const fragment = document.createDocumentFragment();

    selectedFiles.forEach((file, index) => {
      const item = document.createElement("li");
      item.className = "file-pick";

      const main = document.createElement("div");
      main.className = "file-pick-main";

      const name = document.createElement("span");
      name.className = "file-pick-name";
      name.textContent = file.name;
      name.title = file.name;

      const meta = document.createElement("div");
      meta.className = "file-pick-meta";

      const size = document.createElement("span");
      size.textContent = formatBytes(file.size);
      meta.append(size);

      if (ruleEnabled) {
        const ok = matchesRule(file);
        const status = document.createElement("span");
        status.className = `file-pick-status ${ok ? "ok" : "bad"}`;
        status.textContent = ok ? t("upload.ruleLiveOk") : t("upload.ruleLiveBad", { pattern });
        meta.append(status);
      }

      main.append(name, meta);

      const remove = document.createElement("button");
      remove.type = "button";
      remove.className = "file-pick-remove";
      remove.disabled = uploading;
      remove.dataset.index = String(index);
      remove.textContent = t("upload.remove");
      remove.setAttribute("aria-label", t("upload.removeAria", { file: file.name }));

      item.append(main, remove);
      fragment.append(item);
    });

    fileList.replaceChildren(fragment);
    uploadButton.disabled = uploading || !selectedFiles.length;
    updateRuleExample();
  }

  function addFiles(incoming) {
    if (uploading) {
      return;
    }
    clearMessage();

    const files = Array.from(incoming || []);
    if (!files.length) {
      return;
    }

    if (!allowMultiple) {
      if (files.length > 1) {
        selectedFiles = [];
        renderFiles();
        showMessage(t("js.tooManyFiles", { max: 1 }));
        return;
      }

      const error = validateBasics(files[0]);
      if (error) {
        selectedFiles = [];
        renderFiles();
        showMessage(error);
        return;
      }

      selectedFiles = [files[0]];
      renderFiles();
      return;
    }

    const errors = [];
    for (const file of files) {
      if (selectedFiles.length >= maxFiles) {
        errors.push(t("js.tooManyFiles", { max: maxFiles }));
        break;
      }

      if (selectedFiles.some((existing) =>
        existing.name === file.name && existing.size === file.size && existing.lastModified === file.lastModified)) {
        errors.push(t("js.duplicateFile", { file: file.name }));
        continue;
      }

      const error = validateBasics(file);
      if (error) {
        errors.push(error);
        continue;
      }

      selectedFiles.push(file);
    }

    renderFiles();
    if (errors.length) {
      showMessage(errors[0]);
    }
  }

  function removeFileAt(index) {
    if (uploading) {
      return;
    }
    if (index < 0 || index >= selectedFiles.length) {
      return;
    }
    selectedFiles.splice(index, 1);
    clearMessage();
    renderFiles();
  }

  dropzone.addEventListener("click", () => {
    if (!uploading) {
      fileInput.click();
    }
  });

  dropzone.addEventListener("keydown", (event) => {
    if (event.key === "Enter" || event.key === " ") {
      event.preventDefault();
      if (!uploading) {
        fileInput.click();
      }
    }
  });

  dropzone.addEventListener("dragover", (event) => {
    event.preventDefault();
    if (!uploading) {
      dropzone.classList.add("dragover");
    }
  });

  dropzone.addEventListener("dragleave", () => {
    dropzone.classList.remove("dragover");
  });

  dropzone.addEventListener("drop", (event) => {
    event.preventDefault();
    dropzone.classList.remove("dragover");
    if (uploading) {
      return;
    }

    const files = event.dataTransfer && event.dataTransfer.files
      ? Array.from(event.dataTransfer.files)
      : [];
    addFiles(files);
  });

  fileInput.addEventListener("change", () => {
    const files = fileInput.files ? Array.from(fileInput.files) : [];
    fileInput.value = "";
    addFiles(files);
  });

  fileList.addEventListener("click", (event) => {
    const button = event.target.closest(".file-pick-remove");
    if (button) {
      removeFileAt(Number(button.dataset.index));
    }
  });

  for (const control of fieldControls) {
    control.input.addEventListener("input", () => {
      clearFieldError(control);
      clearMessage();
      renderFiles();
    });
  }

  cancelButton.addEventListener("click", () => {
    if (request) {
      request.abort();
    }
  });

  form.addEventListener("submit", (event) => {
    event.preventDefault();

    if (uploading) {
      return;
    }

    clearMessage();

    if (!validateFields()) {
      return;
    }

    if (!selectedFiles.length) {
      showMessage(t("js.chooseFile"));
      return;
    }

    for (const file of selectedFiles) {
      const basicError = validateBasics(file);
      if (basicError) {
        showMessage(basicError);
        return;
      }
    }

    if (ruleEnabled && ruleReferencedFieldsFilled()) {
      const pattern = describePattern(ruleTemplate);
      for (const file of selectedFiles) {
        if (!matchesRule(file)) {
          const example = buildExample(file) || pattern;
          showMessage(t("js.fileNameRuleMismatch", { file: file.name, pattern, example }));
          return;
        }
      }
    } else if (ruleEnabled) {
      if (!validateFields()) {
        return;
      }
      showMessage(t("js.chooseFile"));
      return;
    }

    const formData = new FormData();
    formData.append("token", tokenInput.value);
    for (const control of fieldControls) {
      formData.append(control.key, control.input.value.trim());
    }
    for (const file of selectedFiles) {
      formData.append("files", file, file.name);
    }

    const xhr = new XMLHttpRequest();
    request = xhr;
    setBusy(true);
    setProgress(0);
    progressText.textContent = t("upload.preparing");

    xhr.open("POST", `/api/upload?lang=${encodeURIComponent(language)}`, true);
    xhr.setRequestHeader("X-Upload-Token", tokenInput.value);

    xhr.upload.addEventListener("progress", (progressEvent) => {
      if (progressEvent.lengthComputable && progressEvent.total > 0) {
        setProgress((progressEvent.loaded / progressEvent.total) * 100);
      }
    });

    xhr.addEventListener("load", () => {
      request = null;
      setBusy(false);

      let data = null;
      try {
        data = JSON.parse(xhr.responseText);
      } catch {
        data = null;
      }

      if (xhr.status >= 200 && xhr.status < 300 && data && data.ok) {
        setProgress(100);
        form.hidden = true;
        successPanel.hidden = false;
        const names = Array.isArray(data.fileNames) && data.fileNames.length
          ? data.fileNames
          : (data.fileName ? [data.fileName] : selectedFiles.map((file) => file.name));
        savedFileList.replaceChildren();
        for (const savedName of names) {
          const item = document.createElement("li");
          item.textContent = savedName;
          savedFileList.append(item);
        }
        successPanel.scrollIntoView({ behavior: "smooth", block: "center" });
        return;
      }

      let text = t("js.uploadFailed");
      if (data && typeof data.message === "string" && data.message) {
        text = data.message;
      } else if (xhr.status === 413) {
        text = t("js.fileTooLargeNoName", { max: maxMb });
      } else if (xhr.status === 0) {
        text = t("js.connection");
      } else if (xhr.status) {
        text = t("js.httpError", { status: xhr.status });
      }

      progressWrap.hidden = true;
      showMessage(text);
    });

    xhr.addEventListener("error", () => {
      request = null;
      setBusy(false);
      progressWrap.hidden = true;
      showMessage(t("js.connection"));
    });

    xhr.addEventListener("abort", () => {
      request = null;
      setBusy(false);
      progressWrap.hidden = true;
      setProgress(0);
      showMessage(t("js.cancelled"));
    });

    xhr.send(formData);
  });

  uploadAgain.addEventListener("click", () => {
    form.hidden = false;
    successPanel.hidden = true;
    form.reset();
    tokenInput.value = tokenInput.defaultValue;
    selectedFiles = [];
    savedFileList.replaceChildren();
    progressWrap.hidden = true;
    setProgress(0);
    clearMessage();
    for (const control of fieldControls) {
      clearFieldError(control);
    }
    uploadButton.disabled = true;
    uploadButton.textContent = t("upload.start");
    renderFiles();
    if (fieldControls.length) {
      fieldControls[0].input.focus();
    } else {
      dropzone.focus();
    }
  });

  renderFiles();
})();
