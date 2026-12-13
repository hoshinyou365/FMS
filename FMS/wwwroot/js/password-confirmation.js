(() => {
    "use strict";

    const selector = 'input[data-match-field]';

    function validate(input) {
        if (!(input instanceof HTMLInputElement)) return true;
        const target = document.querySelector(input.dataset.matchField || "");
        if (!(target instanceof HTMLInputElement)) {
            input.setCustomValidity("The password confirmation field is not configured correctly.");
            return false;
        }
        const matches = input.value === target.value;
        input.setCustomValidity(matches || !input.value ? "" : "The passwords do not match.");
        return matches || !input.value;
    }

    document.addEventListener("input", event => {
        const changed = event.target;
        if (!(changed instanceof HTMLInputElement)) return;
        if (changed.matches(selector)) validate(changed);
        document.querySelectorAll(selector).forEach(input => {
            if (input.dataset.matchField === `#${changed.id}`) validate(input);
        });
    });

    document.addEventListener("change", event => {
        const input = event.target;
        if (input instanceof HTMLInputElement && input.matches(selector)) validate(input);
    });

    document.addEventListener("submit", event => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement)) return;
        for (const input of form.querySelectorAll(selector)) {
            if (!validate(input)) {
                event.preventDefault();
                input.reportValidity();
                input.focus();
                return;
            }
        }
    }, true);
})();
