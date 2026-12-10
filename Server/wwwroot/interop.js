window.getSelectionStart = (element) => {
    return element.selectionStart;
}

window.invokeClick = elementId => {
    document.getElementById(elementId).click();
}

window.invokeConfirm = async (message) => {
    return confirm(message);
}

window.invokePrompt = async (message) => {
    return prompt(message);
}

window.preventTabOut = (element) => {
    element.addEventListener("keydown", ev => {
        if (ev.key.toLowerCase() == "tab") {
            ev.preventDefault();
        }
    })
}
window.scrollToEnd = (element) => {
    if (!element) {
        return;
    }

    element.scrollTop = element.scrollHeight;
}
window.scrollToElement = (element) => {
    window.setTimeout(() => {
        window.scrollTo({ top: element.offsetTop, behavior: "smooth"});
    }, 200);

}

/**
 * @param {string} text
 * @returns {Promise<boolean>}
 */
window.setClipboardText = async (text) => {
    try {
        await navigator.clipboard.writeText(text);
        return true;
    }
    catch (ex) {
        console.error(ex);
        return false;
    }
}

window.openWindow = (url, target) => {
    window.open(url, target);
}


// Baixa um arquivo gerado no servidor (exportações).
window.remotelyDownloadFile = (fileName, contentType, base64) => {
    const bytes = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
    const url = URL.createObjectURL(new Blob([bytes], { type: contentType }));
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10000);
};

// Abre a impressão de um relatório HTML (o navegador oferece "Salvar como PDF").
// O relatório fica num iframe isolado, sem scripts.
window.remotelyPrintHtml = (html) => {
    const frame = document.createElement("iframe");
    frame.setAttribute("sandbox", "allow-modals allow-same-origin");
    frame.style.position = "fixed";
    frame.style.right = "0";
    frame.style.bottom = "0";
    frame.style.width = "0";
    frame.style.height = "0";
    frame.style.border = "0";
    frame.onload = () => {
        setTimeout(() => {
            frame.contentWindow.focus();
            frame.contentWindow.print();
            setTimeout(() => frame.remove(), 60000);
        }, 200);
    };
    frame.srcdoc = html;
    document.body.appendChild(frame);
};

window.remotelyScrollIntoView = (id) => {
    const el = document.getElementById(id);
    if (el) {
        el.scrollIntoView({ behavior: "smooth", block: "start" });
    }
};

// Tema: "dark", "light" ou "system" (segue o sistema operacional e muda junto com ele).
// Os dois CSS do Bootstrap estão na página; aqui só muda qual vale e a classe do body. Sem recarregar.
window.remotelyTheme = (() => {
    const query = window.matchMedia ? window.matchMedia("(prefers-color-scheme: dark)") : null;
    let mode = "dark";

    const isDark = () => mode === "dark" || (mode === "system" && !!query && query.matches);

    const paint = () => {
        const dark = isDark();
        const set = (id, on) => {
            const link = document.getElementById(id);
            if (link) {
                link.media = on ? "all" : "not all";
            }
        };
        set("rm-theme-dark", dark);
        set("rm-theme-dark-custom", dark);
        set("rm-theme-light", !dark);
        set("rm-theme-light-custom", !dark);
        document.body.classList.toggle("theme-dark", dark);
        document.body.classList.toggle("theme-light", !dark);
        document.body.dataset.theme = mode;
        const meta = document.querySelector('meta[name="color-scheme"]');
        if (meta) {
            meta.content = mode === "system" ? "light dark" : (dark ? "dark" : "light");
        }
    };

    if (query) {
        const onChange = () => { if (mode === "system") { paint(); } };
        query.addEventListener ? query.addEventListener("change", onChange) : query.addListener(onChange);
    }

    return {
        init(initial) {
            mode = (initial || "dark").toLowerCase();
            paint();
        },
        apply(next) {
            mode = (next || "dark").toLowerCase();
            paint();
        }
    };
})();
