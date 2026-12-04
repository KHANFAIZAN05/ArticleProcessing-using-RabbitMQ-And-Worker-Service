(() => {
    const storageKey = "article-studio-theme";
    const root = document.documentElement;

    function applyTheme(theme) {
        if (theme === "light" || theme === "dark") {
            root.dataset.theme = theme;
        } else {
            delete root.dataset.theme;
        }
    }

    try {
        applyTheme(localStorage.getItem(storageKey));
    } catch {
        // Use the system theme when storage is unavailable.
    }

    window.articleStudioTheme = {
        get: () => root.dataset.theme ?? "system",
        set(theme) {
            applyTheme(theme);
            try {
                if (root.dataset.theme) {
                    localStorage.setItem(storageKey, root.dataset.theme);
                } else {
                    localStorage.removeItem(storageKey);
                }
            } catch {
                // The selected theme still applies to the current page.
            }
        }
    };

    const popovers = new Map();
    let nextPopoverId = 0;

    document.addEventListener("pointerdown", event => {
        for (const [id, popover] of popovers) {
            if (!popover.element.isConnected) {
                popovers.delete(id);
            } else if (!popover.element.contains(event.target)) {
                popover.dotNetRef.invokeMethodAsync("CloseFromOutsideAsync");
            }
        }

        for (const menu of document.querySelectorAll("details.account-menu[open]")) {
            if (!menu.contains(event.target)) {
                menu.removeAttribute("open");
            }
        }
    }, true);

    window.articleStudioPopover = {
        register(element, dotNetRef) {
            const id = ++nextPopoverId;
            popovers.set(id, { element, dotNetRef });
            return id;
        },
        unregister(id) {
            popovers.delete(id);
        }
    };
})();