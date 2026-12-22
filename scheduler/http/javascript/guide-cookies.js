function setCookie(name, value, days) {
    const expires = new Date(Date.now() + (days || 1) * 86400000);
    document.cookie = name + '=' + encodeURIComponent(value) + ';expires=' + expires.toUTCString();
}

function readCookie(name) {
    const prefix = name + '=';
    const entry = document.cookie.split(/;\s*/).find(item => item.startsWith(prefix));
    if (!entry) return '';
    try { return decodeURIComponent(entry.slice(prefix.length)); }
    catch { return ''; }
}
