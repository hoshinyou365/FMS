(() => {
    "use strict";

    const root = document.querySelector("[data-job-wizard]");
    if (!root) return;

    const form = root.querySelector("form");
    const steps = [...root.querySelectorAll("[data-job-step]")];
    const indicators = [...root.querySelectorAll("[data-step-indicator]")];
    const back = root.querySelector("[data-wizard-back]");
    const next = root.querySelector("[data-wizard-next]");
    const submit = root.querySelector("[data-wizard-submit]");
    const storageKey = `fms-job-wizard-draft-v1:${root.dataset.userId || "guest"}`;
    const maxDraftAgeMs = 2 * 60 * 60 * 1000;
    let current = 1;
    let submitting = false;

    const input = name => form.querySelector(`[name="${name}"]`);
    const get = name => input(name)?.value?.trim() || "";
    const setReview = (name, value) => {
        const target = root.querySelector(`[data-review="${name}"]`);
        if (target) target.textContent = value || "—";
    };

    function expectedDate() {
        const start = get("StartDateUtc");
        const days = Number(get("ExpectedDays"));
        const output = document.getElementById("expected-completion-date");
        const hidden = input("DeadlineUtc");
        if (!start || !Number.isFinite(days) || days < 1) {
            if (output) output.textContent = "Choose a start date and duration";
            if (hidden) hidden.value = "";
            return "";
        }
        const date = new Date(`${start}T12:00:00`);
        date.setDate(date.getDate() + days);
        const iso = `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
        const display = date.toLocaleDateString(undefined, { weekday: "short", day: "2-digit", month: "short", year: "numeric" });
        if (output) output.textContent = display;
        if (hidden) hidden.value = iso;
        return display;
    }

    function refreshReview() {
        const category = input("CategoryId");
        setReview("Title", get("Title"));
        setReview("Description", get("Description"));
        setReview("CategoryId", category?.selectedOptions?.[0]?.textContent?.trim() || "Any category");
        const minBudget = get("MinimumBudget");
        const maxBudget = get("Budget");
        const budgetText = minBudget && maxBudget
            ? `RM ${Number(minBudget).toFixed(2)} – RM ${Number(maxBudget).toFixed(2)}`
            : maxBudget ? `Up to RM ${Number(maxBudget).toFixed(2)}`
                : minBudget ? `From RM ${Number(minBudget).toFixed(2)}` : "Open to proposals";
        setReview("Budget", budgetText);
        setReview("StartDateUtc", get("StartDateUtc"));
        setReview("ExpectedDays", get("ExpectedDays") ? `${get("ExpectedDays")} days` : "Not specified");
        setReview("DeadlineUtc", expectedDate());
        setReview("RequiredSkills", get("RequiredSkills"));
        setReview("Attachments", [...(input("Attachments")?.files || [])].map(file => file.name).join(", ") || "None");
        const stepItems = root.querySelectorAll("#progress-step-editor input[name$='.Title'], #progress-step-editor input[name='ProgressSteps[].Title']");
        setReview("ProgressSteps", stepItems.length ? `${stepItems.length} steps configured` : "Template steps selected");
    }

    function saveDraft() {
        if (submitting) return;
        const entries = [];
        for (const field of form.querySelectorAll("input[name], textarea[name], select[name]")) {
            if (field.type === "file" || field.name === "__RequestVerificationToken") continue;
            entries.push({
                name: field.name,
                type: field.type,
                value: field.value,
                checked: field.type === "checkbox" || field.type === "radio" ? field.checked : undefined
            });
        }
        try {
            sessionStorage.setItem(storageKey, JSON.stringify({ savedAt: Date.now(), entries }));
        } catch {
            // Storage can be disabled or full; the form remains usable without it.
        }
    }

    function restoreDraft() {
        let saved;
        try {
            saved = JSON.parse(sessionStorage.getItem(storageKey) || "null");
        } catch {
            saved = null;
        }
        if (!saved || !Array.isArray(saved.entries)) return;
        if (!saved.savedAt || Date.now() - saved.savedAt > maxDraftAgeMs) {
            sessionStorage.removeItem(storageKey);
            return;
        }

        const controlsByName = new Map();
        for (const field of form.querySelectorAll("input[name], textarea[name], select[name]")) {
            if (field.type === "file" || field.name === "__RequestVerificationToken") continue;
            if (!controlsByName.has(field.name)) controlsByName.set(field.name, []);
            controlsByName.get(field.name).push(field);
        }
        const used = new Map();
        for (const entry of saved.entries) {
            const controls = controlsByName.get(entry.name);
            if (!controls?.length) continue;
            const index = used.get(entry.name) || 0;
            const field = controls[index] || controls[0];
            used.set(entry.name, index + 1);
            if (field.type === "checkbox" || field.type === "radio") {
                field.checked = Boolean(entry.checked);
            } else {
                field.value = entry.value ?? "";
            }
            field.dispatchEvent(new Event("input", { bubbles: true }));
            field.dispatchEvent(new Event("change", { bubbles: true }));
        }
        refreshReview();
    }

    function applyBusinessValidation() {
        const title = input("Title");
        if (title) {
            const value = title.value.trim();
            title.setCustomValidity(value && !/[\p{L}\p{N}]{2}/u.test(value)
                ? "Use at least two letters or numbers. Symbols alone are not accepted." : "");
        }
        const description = input("Description");
        if (description) {
            const value = description.value.trim();
            description.setCustomValidity(value && (value.length < 20 || !/[\p{L}\p{N}]{5}/u.test(value))
                ? "Write at least 20 characters and include meaningful words or numbers." : "");
        }
        const skills = input("RequiredSkills");
        if (skills) {
            const value = skills.value.trim();
            const count = value ? value.split(",").map(item => item.trim()).filter(Boolean).length : 0;
            skills.setCustomValidity(value && (!/^[\p{L}\p{N}\s,#.+&()/'-]+$/u.test(value) || count > 20)
                ? "Enter up to 20 skills. Use words, numbers and commas only." : "");
        }
        const languages = input("RequiredLanguages");
        if (languages) {
            const value = languages.value.trim();
            languages.setCustomValidity(value && !/^[\p{L}\p{N}\s,#.+&()/'-]+$/u.test(value)
                ? "Use valid language names separated by commas." : "");
        }
        const min = input("MinimumBudget");
        const max = input("Budget");
        for (const field of [min, max]) {
            if (!field) continue;
            const value = field.value.trim();
            field.setCustomValidity(value && (!Number.isFinite(Number(value)) || Number(value) <= 0 || !/^\d+(?:\.\d{1,2})?$/.test(value))
                ? "Enter an amount greater than RM0 with no more than two decimal places." : "");
        }
        if (min && max && min.value && max.value && Number(min.value) > Number(max.value))
            min.setCustomValidity("Minimum budget cannot exceed maximum budget.");
        const start = input("StartDateUtc");
        if (start && start.value) {
            const today = new Date();
            today.setHours(0, 0, 0, 0);
            const selected = new Date(`${start.value}T00:00:00`);
            start.setCustomValidity(selected < today ? "The project start date cannot be in the past." : "");
        }
    }

    function validateStep(number) {
        const section = steps.find(item => Number(item.dataset.jobStep) === number);
        if (!section) return true;
        const controls = [...section.querySelectorAll("input, textarea, select")].filter(el => !el.disabled && el.type !== "hidden");
        applyBusinessValidation();
        for (const control of controls) {
            if (control.type === "file" && control.files.length > 5) {
                control.setCustomValidity("Choose no more than five attachments.");
            } else {
                control.setCustomValidity("");
            }
            if (!control.checkValidity()) {
                // Reveal the owning panel before asking the browser to focus it.
                show(number);
                control.reportValidity();
                control.focus({ preventScroll: false });
                return false;
            }
        }
        return true;
    }

    function show(number) {
        current = number;
        for (const section of steps) section.hidden = Number(section.dataset.jobStep) !== number;
        for (const indicator of indicators) {
            const n = Number(indicator.dataset.stepIndicator);
            indicator.classList.toggle("is-current", n === number);
            indicator.classList.toggle("is-complete", n < number);
            if (n === number) indicator.setAttribute("aria-current", "step");
            else indicator.removeAttribute("aria-current");
        }
        if (back) back.hidden = number === 1;
        if (next) next.hidden = number === 3;
        if (submit) submit.hidden = number !== 3;
        if (number === 3) refreshReview();
        root.scrollIntoView({ behavior: "smooth", block: "start" });
    }

    restoreDraft();
    next?.addEventListener("click", () => {
        if (!validateStep(current)) return;
        saveDraft();
        show(Math.min(3, current + 1));
    });
    back?.addEventListener("click", () => {
        saveDraft();
        show(Math.max(1, current - 1));
    });

    form.addEventListener("input", saveDraft);
    form.addEventListener("change", saveDraft);
    form.addEventListener("submit", event => {
        for (let number = 1; number <= 3; number++) {
            if (!validateStep(number)) {
                event.preventDefault();
                show(number);
                return;
            }
        }
        if (submitting) {
            event.preventDefault();
            return;
        }
        expectedDate();
        saveDraft();
        submitting = true;
        if (submit) {
            submit.disabled = true;
            submit.setAttribute("aria-busy", "true");
            submit.textContent = "Publishing…";
        }
    });

    for (const fieldName of ["StartDateUtc", "ExpectedDays", "MinimumBudget", "Budget"]) {
        input(fieldName)?.addEventListener("input", refreshReview);
        input(fieldName)?.addEventListener("change", refreshReview);
    }
    for (const field of form.querySelectorAll("input, textarea, select")) {
        field.addEventListener("input", refreshReview);
        field.addEventListener("change", refreshReview);
    }
    // A server-side validation response reloads the wizard. Re-enable the
    // publish control and return to the step containing the first invalid field.
    function firstInvalidStep() {
        const invalid = form.querySelector(".input-validation-error, [aria-invalid='true']");
        if (invalid) {
            const panel = invalid.closest("[data-job-step]");
            if (panel) return Number(panel.dataset.jobStep);
        }
        return 1;
    }

    window.addEventListener("pageshow", () => {
        submitting = false;
        if (submit) {
            submit.disabled = false;
            submit.removeAttribute("aria-busy");
            submit.innerHTML = 'Publish job request <span aria-hidden="true">→</span>';
        }
    });

    expectedDate();
    show(firstInvalidStep());
})();
