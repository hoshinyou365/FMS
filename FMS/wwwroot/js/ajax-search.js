(() => {
    "use strict";

    const debounceTimers = new WeakMap();
    let activeRequest = null;

    function getTargetSelector(source) {
        if (source?.dataset?.ajaxTarget) return source.dataset.ajaxTarget;
        if (source?.matches?.("a[data-review-navigation]")) return "#review-results";
        return source?.closest?.("[data-ajax-results]")?.id
            ? `#${source.closest("[data-ajax-results]").id}`
            : null;
    }

    function restoreFocus(target, focusInfo) {
        if (!focusInfo?.name) return;
        const candidates = [...document.querySelectorAll("[data-ajax-search] [name]")];
        const field = (focusInfo.id ? document.getElementById(focusInfo.id) : null)
            || candidates.find(item => item.name === focusInfo.name && item.type === focusInfo.type);
        if (!field) return;
        field.focus({ preventScroll: true });
        if (typeof focusInfo.start === "number" && typeof field.setSelectionRange === "function") {
            try { field.setSelectionRange(focusInfo.start, focusInfo.end); } catch { /* Non-text input. */ }
        }
    }

    async function loadResults(url, selector, options = {}) {
        const target = document.querySelector(selector);
        if (!target) {
            window.location.assign(url.href || url);
            return;
        }

        if (activeRequest) activeRequest.abort();
        activeRequest = new AbortController();
        const request = activeRequest;
        const active = document.activeElement;
        const focusInfo = active && active.name ? {
            id: active.id || "",
            name: active.name,
            type: active.type,
            start: typeof active.selectionStart === "number" ? active.selectionStart : null,
            end: typeof active.selectionEnd === "number" ? active.selectionEnd : null
        } : null;

        target.classList.add("is-ajax-loading");
        target.setAttribute("aria-busy", "true");

        try {
            const requestUrl = new URL(url.href || url, window.location.href);
            const response = await fetch(requestUrl.pathname + requestUrl.search, {
                method: "GET",
                credentials: "same-origin",
                headers: {
                    "X-Requested-With": "XMLHttpRequest",
                    "Accept": "text/html"
                },
                signal: request.signal
            });

            if (!response.ok || response.redirected && new URL(response.url).pathname.toLowerCase().includes("/account/login")) {
                throw new Error("Search request could not be completed.");
            }

            const html = await response.text();
            const parsed = new DOMParser().parseFromString(html, "text/html");
            const replacement = parsed.querySelector(selector);
            const currentTarget = document.querySelector(selector);
            if (!replacement || !currentTarget) throw new Error("The updated results could not be found.");

            currentTarget.replaceWith(replacement);
            document.dispatchEvent(new CustomEvent("fms:ajax-content-updated", { detail: { target: replacement } }));
            syncFilterForms(requestUrl);
            if (options.updateHistory !== false) {
                const historyUrl = new URL(requestUrl.href);
                if (url.hash) historyUrl.hash = url.hash;
                history.pushState({ ...(history.state || {}), ajaxTarget: selector }, "", historyUrl.href);
            }
            restoreFocus(replacement, focusInfo);
            replacement.classList.remove("is-ajax-loading");
            replacement.removeAttribute("aria-busy");
        } catch (error) {
            if (error.name === "AbortError") return;
            target.classList.remove("is-ajax-loading");
            target.removeAttribute("aria-busy");
            // Keep the search usable even if JavaScript enhancement or the request fails.
            window.location.assign(url.href || url);
        } finally {
            if (activeRequest === request) activeRequest = null;
        }
    }

    function buildFormUrl(form) {
        const url = new URL(form.getAttribute("action") || window.location.pathname, window.location.href);
        const params = new URLSearchParams();
        for (const [key, value] of new FormData(form).entries()) {
            if (typeof value === "string" && value !== "") params.append(key, value);
        }
        url.search = params.toString();
        return url;
    }

    function syncFilterForms(url) {
        const requestedUrl = new URL(url.href || url, window.location.href);
        for (const form of document.querySelectorAll("form[data-ajax-search]")) {
            const formUrl = new URL(form.getAttribute("action") || window.location.pathname, window.location.href);
            if (formUrl.pathname !== requestedUrl.pathname) continue;
            for (const field of form.querySelectorAll("input[name], select[name], textarea[name]")) {
                if (field.type === "file" || field.type === "submit" || field.type === "button") continue;
                const values = requestedUrl.searchParams.getAll(field.name);
                if (field.type === "checkbox" || field.type === "radio") {
                    field.checked = values.includes(field.value);
                } else if (field.tagName === "SELECT") {
                    field.value = values[0] ?? "";
                } else {
                    field.value = values[0] ?? "";
                }
            }
        }
    }

    function submitAjaxForm(form) {
        const selector = getTargetSelector(form);
        if (!selector) return;
        const url = buildFormUrl(form);
        loadResults(url, selector);
    }

    document.addEventListener("submit", event => {
        const form = event.target.closest("form[data-ajax-search]");
        if (!form || event.defaultPrevented) return;
        event.preventDefault();
        const timer = debounceTimers.get(form);
        if (timer) clearTimeout(timer);
        submitAjaxForm(form);
    });

    document.addEventListener("input", event => {
        const field = event.target;
        const form = field.closest?.("form[data-ajax-search]");
        if (!form || field.type !== "search" && field.name !== "search" && field.name !== "q") return;
        const previous = debounceTimers.get(form);
        if (previous) clearTimeout(previous);
        debounceTimers.set(form, window.setTimeout(() => submitAjaxForm(form), 350));
    });

    document.addEventListener("change", event => {
        const field = event.target;
        const form = field.closest?.("form[data-ajax-search]");
        if (!form || field.matches("input[type='search'], input[name='search'], input[name='q']")) return;
        const previous = debounceTimers.get(form);
        if (previous) clearTimeout(previous);
        submitAjaxForm(form);
    });

    document.addEventListener("click", event => {
        const link = event.target.closest?.("a[data-ajax-page], a[data-review-navigation]");
        if (!link || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        const selector = getTargetSelector(link);
        if (!selector) return;
        const destination = new URL(link.href, window.location.href);
        if (destination.origin !== window.location.origin) return;
        event.preventDefault();
        loadResults(destination, selector);
    });

    window.addEventListener("popstate", event => {
        const selector = event.state?.ajaxTarget;
        if (selector && document.querySelector(selector)) {
            loadResults(new URL(window.location.href), selector, { updateHistory: false });
        } else {
            window.location.reload();
        }
    });
})();
