(() => {
    "use strict";

    const watchedForms = 'form.account-form, form.service-form';

    function messageFor(control) {
        if (!(control instanceof HTMLElement) || !('validity' in control)) return null;
        const rule = control.dataset.numberRule;
        if (rule === "price") {
            const value = control.value.trim();
            if (!value) return control.required ? "Enter a package price." : null;
            if (!/^(?:\d+)(?:\.\d{1,2})?$/.test(value) || Number(value) <= 0)
                return "Enter a valid price greater than RM 0 (maximum 2 decimal places).";
        }
        if (control.dataset.maxTags) {
            const tags = control.value.split(',').map(tag => tag.trim()).filter(Boolean);
            if (tags.length > Number(control.dataset.maxTags))
                return `Enter no more than ${control.dataset.maxTags} search tags, separated by commas.`;
            if (tags.some(tag => tag.length > 50))
                return "Each search tag must be 50 characters or fewer.";
        }
        if (rule === "days") {
            const value = control.value.trim();
            if (!value) return control.required ? "Enter the delivery time in days." : null;
            if (!/^\d+$/.test(value) || Number(value) < 1 || Number(value) > 3650)
                return "Enter a whole number between 1 and 3650 days.";
        }
        if (control.validity.valid) return null;
        return control.validationMessage || "Please check this value.";
    }

    function showMessage(control) {
        const message = messageFor(control);
        if (!message) return clearMessage(control);
        control.setAttribute('aria-invalid', 'true');
        let output = control.parentElement?.querySelector(`:scope > .client-validation-message[data-for="${CSS.escape(control.id || control.name)}"]`);
        if (!output) {
            output = document.createElement('small');
            output.className = 'client-validation-message';
            output.dataset.for = control.id || control.name;
            output.setAttribute('role', 'alert');
            control.insertAdjacentElement('afterend', output);
        }
        output.textContent = message;
    }

    function clearMessage(control) {
        if (!(control instanceof HTMLElement)) return;
        control.removeAttribute('aria-invalid');
        const key = control.id || control.name;
        control.parentElement?.querySelectorAll('.client-validation-message').forEach(node => {
            if (node.dataset.for === key) node.remove();
        });
    }

    document.addEventListener('invalid', event => {
        const control = event.target;
        if (!(control instanceof HTMLElement) || !control.form?.matches(watchedForms)) return;
        showMessage(control);
    }, true);

    document.addEventListener('input', event => {
        const control = event.target;
        if (!(control instanceof HTMLElement) || !control.form?.matches(watchedForms)) return;
        if (messageFor(control)) showMessage(control);
        else clearMessage(control);
    });

    document.addEventListener('change', event => {
        const control = event.target;
        if (!(control instanceof HTMLElement) || !control.form?.matches(watchedForms)) return;
        if (messageFor(control)) showMessage(control);
        else clearMessage(control);
    });

    document.addEventListener('submit', event => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || !form.matches(watchedForms)) return;
        let firstInvalid = null;
        form.querySelectorAll('[data-number-rule], [data-max-tags]').forEach(control => {
            if (messageFor(control)) {
                showMessage(control);
                firstInvalid ??= control;
            } else clearMessage(control);
        });
        if (firstInvalid) {
            event.preventDefault();
            firstInvalid.focus();
        }
    }, true);
})();
