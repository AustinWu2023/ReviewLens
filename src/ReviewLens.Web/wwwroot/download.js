// 把伺服器產生的文字（例如 HTML 報告）存成檔案下載；內容不會在頁面上執行或顯示。
window.reviewLens = {
    downloadText: function (fileName, content, contentType) {
        const blob = new Blob([content], { type: contentType });
        const url = URL.createObjectURL(blob);
        const link = document.createElement("a");
        link.href = url;
        link.download = fileName;
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }
};

window.reviewLens.scrollToId = function (id) {
    const element = document.getElementById(id);
    if (element) {
        element.scrollIntoView({ behavior: "smooth", block: "center" });
        element.classList.add("flash");
        setTimeout(() => element.classList.remove("flash"), 1500);
    }
};
