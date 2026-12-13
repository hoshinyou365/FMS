(() => {
    "use strict";

    const selector = 'input[type="file"][data-max-bytes], input[type="file"][data-max-files], input[type="file"][data-allowed-extensions]';

    function readList(value) {
        return (value || "").split(",").map(item => item.trim().toLowerCase()).filter(Boolean);
    }

    function getExtension(fileName) {
        const name = String(fileName || "").toLowerCase();
        const slash = Math.max(name.lastIndexOf("/"), name.lastIndexOf("\\"));
        const dot = name.lastIndexOf(".");
        return dot > slash ? name.slice(dot) : "";
    }

    function maxBytesFor(input, extension) {
        const rules = (input.dataset.maxBytesByExtension || "").split(";");
        for (const rule of rules) {
            const [ruleExtension, rawBytes] = rule.split(":");
            if (ruleExtension && ruleExtension.trim().toLowerCase() === extension) {
                const parsed = Number(rawBytes);
                if (Number.isFinite(parsed) && parsed > 0) return parsed;
            }
        }
        const fallback = Number(input.dataset.maxBytes || 0);
        return Number.isFinite(fallback) && fallback > 0 ? fallback : null;
    }

    function validate(input) {
        if (!(input instanceof HTMLInputElement)) return true;
        input.setCustomValidity("");
        const files = Array.from(input.files || []);
        if (!files.length) return true;

        const configuredMaxFiles = Number(input.dataset.maxFiles || (input.multiple ? 5 : 1));
        let maxFiles = configuredMaxFiles;
        const existingCount = Number(input.dataset.existingCount || 0);
        const removeSelector = input.dataset.removeSelector;
        if (Number.isFinite(existingCount) && existingCount > 0 && removeSelector && input.form) {
            const removedCount = input.form.querySelectorAll(`${removeSelector}:checked`).length;
            maxFiles = Math.max(0, configuredMaxFiles - existingCount + removedCount);
        }
        if (Number.isFinite(maxFiles) && maxFiles >= 0 && files.length > maxFiles) {
            input.setCustomValidity(maxFiles === 0
                ? "Remove an existing gallery item before adding another file. The service gallery is limited to five files."
                : `You can add no more than ${maxFiles} file${maxFiles === 1 ? "" : "s"} with the current gallery selection.`);
            return false;
        }

        const allowed = readList(input.dataset.allowedExtensions);
        for (const file of files) {
            const extension = getExtension(file.name);
            if (allowed.length && !allowed.includes(extension)) {
                input.setCustomValidity(`The file “${file.name}” has an unsupported format. Accepted: ${allowed.join(", ")}.`);
                return false;
            }
            const maxBytes = maxBytesFor(input, extension);
            if (maxBytes && file.size > maxBytes) {
                const maxMb = maxBytes / (1024 * 1024);
                const sizeText = Number.isInteger(maxMb) ? String(maxMb) : maxMb.toFixed(1);
                input.setCustomValidity(`The file “${file.name}” exceeds the ${sizeText} MB limit.`);
                return false;
            }
            if (file.size <= 0) {
                input.setCustomValidity(`The file “${file.name}” is empty. Choose another file.`);
                return false;
            }
        }
        return true;
    }

    document.addEventListener("change", event => {
        const input = event.target;
        if (input instanceof HTMLInputElement && input.matches(selector)) {
            validate(input);
        } else if (input instanceof HTMLInputElement && input.name === "RemoveImageIds") {
            const galleryInput = input.form?.querySelector('input[type="file"][data-remove-selector]');
            if (galleryInput instanceof HTMLInputElement) validate(galleryInput);
        }
    }, true);

    // Capture the submit before page-specific wizard handlers so invalid files never
    // reach the server, even on forms that use novalidate for custom step navigation.
    document.addEventListener("submit", event => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement)) return;
        const fileInputs = Array.from(form.querySelectorAll(selector));
        for (const input of fileInputs) {
            if (!validate(input)) {
                event.preventDefault();
                event.stopImmediatePropagation();
                input.reportValidity();
                input.focus();
                return;
            }
        }
    }, true);
})();
