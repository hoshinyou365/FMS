(() => {
    const picker = document.getElementById("progress-template-picker");
    if (!picker) return;

    const templates = JSON.parse(picker.dataset.templates);
    const category = document.getElementById("CategoryId");
    const selectedKey = document.getElementById("ProgressTemplateKey");
    const label = document.getElementById("recommended-template-label");
    const preview = document.getElementById("progress-template-preview");
    const editor = document.getElementById("progress-step-editor");
    const templateSelect = document.getElementById("another-progress-template");

    const findTemplate = key => templates.find(template => template.Key === key) || templates.find(template => template.Key === "default");
    const recommendedKey = () => category?.selectedOptions[0]?.dataset.templateKey || "default";

    function showPreview(template, title) {
        preview.replaceChildren();
        const heading = document.createElement("h3");
        heading.textContent = title;
        preview.append(heading);
        const list = document.createElement("ol");
        for (const step of template.Steps) {
            const item = document.createElement("li");
            item.textContent = step.Title;
            list.append(item);
        }
        preview.append(list);
    }

    function renumberSteps() {
        [...editor.querySelectorAll("[data-progress-step]")].forEach((row, index) => {
            row.querySelectorAll("[data-field]").forEach(input => {
                input.name = `ProgressSteps[${index}].${input.dataset.field}`;
                input.id = `step-${index}-${input.dataset.field}`;
                const label = input.previousElementSibling;
                label.htmlFor = input.id;
                if (input.dataset.field === "Title") label.textContent = `Step ${index + 1} title`;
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
        dueDate.value = step.DueDateUtc ? step.DueDateUtc.slice(0, 10) : "";
        dueDate.dataset.field = "DueDateUtc";

        const actions = document.createElement("div");
        actions.className = "job-card-actions";
        const up = document.createElement("button");
        up.type = "button";
        up.className = "jobs-inline-button";
        up.textContent = "Move up";
        up.addEventListener("click", () => {
            if (row.previousElementSibling) editor.insertBefore(row, row.previousElementSibling);
            renumberSteps();
        });
        const down = document.createElement("button");
        down.type = "button";
        down.className = "jobs-inline-button";
        down.textContent = "Move down";
        down.addEventListener("click", () => {
            if (row.nextElementSibling) editor.insertBefore(row.nextElementSibling, row);
            renumberSteps();
        });
        const remove = document.createElement("button");
        remove.type = "button";
        remove.className = "jobs-danger-button";
        remove.textContent = "Remove step";
        remove.addEventListener("click", () => {
            row.remove();
            renumberSteps();
        });
        actions.append(up, down, remove);
        row.append(titleLabel, title, descriptionLabel, description, dateLabel, dueDate, actions);
        editor.append(row);
        renumberSteps();
    }

    function applyTemplate(template, key) {
        selectedKey.value = key;
        editor.replaceChildren();
        template.Steps.forEach(step => addStep(step));
        showPreview(template, `${template.Name} — customize these steps`);
        label.textContent = `Selected template: ${template.Name}. Edit the steps below before publishing.`;
    }

    function refreshRecommendation() {
        const template = findTemplate(recommendedKey());
        label.textContent = `Recommended for this category: ${template.Name}. Preview it, then choose a template to apply.`;
        if (!selectedKey.value) showPreview(template, `Recommended preview: ${template.Name}`);
    }

    document.getElementById("use-recommended-template").addEventListener("click", () => {
        const key = recommendedKey();
        applyTemplate(findTemplate(key), key);
    });

    document.getElementById("use-another-template").addEventListener("click", () => {
        applyTemplate(findTemplate(templateSelect.value), templateSelect.value);
    });

    document.getElementById("preview-another-template").addEventListener("click", () => {
        const template = findTemplate(templateSelect.value);
        showPreview(template, `Preview: ${template.Name}`);
    });

    document.getElementById("create-custom-steps").addEventListener("click", () => {
        selectedKey.value = "custom";
        editor.replaceChildren();
        addStep();
        showPreview({ Name: "Custom job steps", Steps: [] }, "Create your own steps");
        label.textContent = "Add and customize your own job steps before publishing.";
    });

    document.getElementById("add-progress-step").addEventListener("click", () => {
        if (!selectedKey.value) {
            selectedKey.value = "custom";
            label.textContent = "Add and customize your own job steps before publishing.";
        }
        addStep();
    });

    category?.addEventListener("change", refreshRecommendation);

    if (selectedKey.value && editor.querySelector("[data-progress-step]")) {
        const selectedTemplate = findTemplate(selectedKey.value);
        label.textContent = `Selected template: ${selectedTemplate.Name}. Edit the steps below before publishing.`;
        showPreview(selectedTemplate, `${selectedTemplate.Name} — customize these steps`);
        renumberSteps();
    } else {
        const initialSteps = JSON.parse(editor.dataset.initialSteps || "[]");
        if (selectedKey.value && initialSteps.length) {
            initialSteps.forEach(step => addStep(step));
            const errors = JSON.parse(editor.dataset.fieldErrors || "{}");
            for (const field of editor.querySelectorAll("[data-field]")) {
                const message = errors[field.name];
                if (!message) continue;
                const error = document.createElement("span");
                error.id = field.id + "-error";
                error.className = "field-validation-error";
                error.textContent = message;
                field.setAttribute("aria-invalid", "true");
                field.setAttribute("aria-describedby", error.id);
                field.after(error);
            }
            const name = selectedKey.value === "custom" ? "Custom job steps" : findTemplate(selectedKey.value).Name;
            label.textContent = `Selected template: ${name}. Edit the steps below before publishing.`;
            showPreview({ Name: name, Steps: initialSteps.map(step => ({ Title: step.Title })) }, `${name} — customize these steps`);
        } else {
            selectedKey.value = "";
            refreshRecommendation();
        }
    }
})();
