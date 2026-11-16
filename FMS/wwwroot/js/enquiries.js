(() => {
    'use strict';

    const resetForms = () => {
        document.querySelectorAll('[data-enquiry-form]').forEach(form => {
            delete form.dataset.submitting;
            form.removeAttribute('aria-busy');
            form.querySelectorAll('button[type="submit"]').forEach(button => {
                button.disabled = false;
                if (button.dataset.originalHtml) button.innerHTML = button.dataset.originalHtml;
            });
        });
    };

    document.querySelectorAll('[data-enquiry-form]').forEach(form => {
        form.addEventListener('submit', event => {
            if (form.dataset.submitting) {
                event.preventDefault();
                return;
            }
            form.dataset.submitting = 'true';
            form.setAttribute('aria-busy', 'true');
            form.querySelectorAll('button[type="submit"]').forEach(button => {
                button.dataset.originalHtml = button.innerHTML;
                button.textContent = button.dataset.busyText || 'Saving...';
                button.disabled = true;
            });
        });
    });

    document.querySelectorAll('[data-character-count]').forEach(field => {
        const counter = document.getElementById(field.dataset.characterCount);
        const update = () => {
            if (counter) counter.textContent = `${field.value.length.toLocaleString()} / ${field.maxLength.toLocaleString()}`;
        };
        field.addEventListener('input', update);
        update();
    });

    document.querySelectorAll('[data-dismiss-notice]').forEach(button => {
        button.addEventListener('click', () => {
            button.closest('[data-feedback]')?.remove();
            document.getElementById('main-content')?.focus({ preventScroll: true });
        });
    });

    document.querySelector('[data-feedback]')?.focus({ preventScroll: true });
    window.addEventListener('pageshow', resetForms);
})();
