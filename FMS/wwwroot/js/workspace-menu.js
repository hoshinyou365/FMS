(() => {
    const toggle = document.querySelector(".workspace-menu-toggle");
    if (!toggle) return;
    const sidebar = toggle.closest(".workspace-sidebar");
    sidebar.classList.add("has-menu");
    function setOpen(open) {
        toggle.setAttribute("aria-expanded", String(open));
        sidebar.classList.toggle("menu-open", open);
    }
    toggle.addEventListener("click", () => setOpen(toggle.getAttribute("aria-expanded") !== "true"));
    sidebar.addEventListener("keydown", event => {
        if (event.key === "Escape" && sidebar.classList.contains("menu-open")) {
            setOpen(false);
            toggle.focus();
        }
    });
})();
