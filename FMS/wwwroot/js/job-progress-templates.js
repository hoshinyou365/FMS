(() => {
    "use strict";

    const picker = document.getElementById("progress-template-picker");
    if (!picker) return;

    const templates = JSON.parse(picker.dataset.templates || "[]");
    const category = document.getElementById("CategoryId");
    const selectedKey = document.getElementById("ProgressTemplateKey");
    const label = document.getElementById("recommended-template-label");
    const preview = document.getElementById("progress-template-preview");
    const editor = document.getElementById("progress-step-editor");
    const templateSelect = document.getElementById("another-progress-template");
    const addButton = document.getElementById("add-progress-step");
    const customButton = document.getElementById("create-custom-steps");

    const findTemplate = key => templates.find(template => template.Key === key) || templates.find(template => template.Key === "default") || { Key: "default", Name: "Default steps", Steps: [] };
    const recommendedKey = () => category?.selectedOptions?.[0]?.dataset.templateKey || "default";
    let lastRecommendedKey = recommendedKey();

    function currentSteps() {
        return [...editor.querySelectorAll("[data-progress-step]")].map(row => ({
            Title: row.querySelector("[data-field='Title']")?.value || "",
            Description: row.querySelector("[data-field='Description']")?.value || "",
            DueDateUtc: row.querySelector("[data-field='DueDateUtc']")?.value || ""
        }));
    }

    function showPreview(template, title) {
        preview.replaceChildren();
        const heading = document.createElement("h3");
        heading.textContent = title;
        preview.append(heading);

        const steps = template.Steps || [];
        if (!steps.length) {
            const empty = document.createElement("p");
            empty.className = "job-template-preview-empty";
            empty.textContent = "Add a step below to build your own workflow.";
            preview.append(empty);
            return;
        }

        const list = document.createElement("ol");
        steps.forEach((step, index) => {
            const item = document.createElement("li");
            const stepTitle = document.createElement("strong");
            stepTitle.textContent = step.Title || `Step ${index + 1}`;
            item.append(stepTitle);
            if (step.Description) {
                const description = document.createElement("p");
                description.textContent = step.Description;
                item.append(description);
            }
            if (step.DueDateUtc) {
                const date = document.createElement("small");
                date.textContent = `Due: ${step.DueDateUtc.slice(0, 10)}`;
                item.append(date);
            }
            list.append(item);
        });
        preview.append(list);
    }

    function renumberSteps() {
        [...editor.querySelectorAll("[data-progress-step]")].forEach((row, index) => {
            row.querySelectorAll("[data-field]").forEach(field => {
                field.name = `ProgressSteps[${index}].${field.dataset.field}`;
                field.id = `step-${index}-${field.dataset.field}`;
                const fieldLabel = field.previousElementSibling;
                if (fieldLabel?.tagName === "LABEL") {
                    fieldLabel.htmlFor = field.id;
                    if (field.dataset.field === "Title") fieldLabel.textContent = `Step ${index + 1} title`;
                }
            });
        });
    }

    function addStep(step = {}) {
        const index = editor.querySelectorAll("[data-progress-step]").length;
        const row = document.createElement("article");
        row.className = "job-card";
        row.dataset.progressStep = "";

        const titleLabel = document.createElement("label");
        titleLabel.textContent = `Step ${index + 1} title`;
        const title = document.createElement("input");
        title.type = "text";
        title.maxLength = 200;
        title.required = true;
        title.value = step.Title || "";
        title.dataset.field = "Title";

        const descriptionLabel = document.createElement("label");
        descriptionLabel.textContent = "Description (optional)";
        const description = document.createElement("textarea");
        description.maxLength = 2000;
        description.rows = 2;
        description.value = step.Description || "";
        description.dataset.field = "Description";

        const dateLabel = document.createElement("label");
        dateLabel.textContent = "Due date (optional)";
        const dueDate = document.createElement("input");
        dueDate.type = "date";
        dueDate.value = step.DueDateUtc ? String(step.DueDateUtc).slice(0, 10) : "";
        dueDate.dataset.field = "DueDateUtc";

        const actions = document.createElement("div");
        actions.className = "job-card-actions";

        const makeAction = (text, className, action) => {
            const button = document.createElement("button");
            button.type = "button";
            button.className = className;
            button.textContent = text;
            button.addEventListener("click", action);
            return button;
        };

        actions.append(
            makeAction("Move up", "jobs-inline-button", () => {
                if (row.previousElementSibling) editor.insertBefore(row, row.previousElementSibling);
                renumberSteps();
                refreshCustomPreview();
            }),
            makeAction("Move down", "jobs-inline-button", () => {
                if (row.nextElementSibling) editor.insertBefore(row.nextElementSibling, row);
                renumberSteps();
                refreshCustomPreview();
            }),
            makeAction("Remove step", "jobs-danger-button", () => {
                row.remove();
                renumberSteps();
                refreshCustomPreview();
            })
        );

        row.append(titleLabel, title, descriptionLabel, description, dateLabel, dueDate, actions);
        editor.append(row);
        renumberSteps();
        return row;
    }

    function refreshCustomPreview() {
        showPreview({ Name: "Custom job steps", Steps: currentSteps() }, "Live preview — custom job steps");
    }

    function applyTemplate(template, key) {
        selectedKey.value = key;
        if (templateSelect && [...templateSelect.options].some(option => option.value === key)) {
            templateSelect.value = key;
        }
        editor.replaceChildren();
        (template.Steps || []).forEach(step => addStep(step));
        showPreview(template, `${template.Name} — live preview`);
        label.textContent = `Selected template: ${template.Name}. The preview and editable steps update automatically.`;
    }

    function applyRecommendedTemplate() {
        const key = recommendedKey();
        const template = findTemplate(key);
        applyTemplate(template, key);
        lastRecommendedKey = key;
    }

    // Selecting a template immediately updates the preview and populates editable steps.
    templateSelect?.addEventListener("change", () => {
        const key = templateSelect.value;
        applyTemplate(findTemplate(key), key);
    });

    // When the job category changes, automatically use the new recommended template
    // unless the user has deliberately selected a different template or custom steps.
    category?.addEventListener("change", () => {
        const selectedWasRecommended = !selectedKey.value || selectedKey.value === lastRecommendedKey;
        const nextKey = recommendedKey();
        lastRecommendedKey = nextKey;
        if (selectedWasRecommended) applyTemplate(findTemplate(nextKey), nextKey);
    });

    customButton?.addEventListener("click", () => {
        selectedKey.value = "custom";
        if (templateSelect) templateSelect.value = "";
        editor.replaceChildren();
        addStep();
        label.textContent = "Custom workflow selected. Add, edit and reorder steps; the preview updates as you type.";
        refreshCustomPreview();
    });

    addButton?.addEventListener("click", () => {
        if (!selectedKey.value || selectedKey.value !== "custom") {
            selectedKey.value = "custom";
            if (templateSelect) templateSelect.value = "";
            label.textContent = "Custom workflow selected. Add, edit and reorder steps; the preview updates as you type.";
        }
        addStep();
        refreshCustomPreview();
    });

    editor.addEventListener("input", event => {
        if (event.target.matches("[data-field]")) refreshCustomPreview();
    });
    editor.addEventListener("change", event => {
        if (event.target.matches("[data-field]")) refreshCustomPreview();
    });

    const initialSteps = JSON.parse(editor.dataset.initialSteps || "[]");
    const fieldErrors = JSON.parse(editor.dataset.fieldErrors || "{}");

    if (selectedKey.value === "custom") {
        initialSteps.forEach(step => addStep(step));
        if (!initialSteps.length) addStep();
        label.textContent = "Custom workflow selected. The preview updates as you edit the steps.";
        refreshCustomPreview();
    } else if (selectedKey.value && initialSteps.length) {
        initialSteps.forEach(step => addStep(step));
        const selectedTemplate = findTemplate(selectedKey.value);
        const displayName = selectedTemplate.Key === selectedKey.value ? selectedTemplate.Name : "Custom job steps";
        label.textContent = `Selected template: ${displayName}. The preview and editable steps are ready.`;
        showPreview({ Name: displayName, Steps: initialSteps }, `${displayName} — live preview`);
        if (templateSelect && [...templateSelect.options].some(option => option.value === selectedKey.value)) {
            templateSelect.value = selectedKey.value;
        }
    } else {
        applyRecommendedTemplate();
    }

    for (const [name, message] of Object.entries(fieldErrors)) {
        const field = editor.querySelector(`[name="${CSS.escape(name)}"]`);
        if (!field || !message) continue;
        const error = document.createElement("span");
        error.className = "field-validation-error";
        error.textContent = message;
        field.setAttribute("aria-invalid", "true");
        field.after(error);
    }
})();
