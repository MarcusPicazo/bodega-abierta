/**
 * Spreadsheet-safe CSV: quotes what needs quoting and disarms cells that Excel would run as a formula
 * (product and donor names are typed by people).
 */
export function toCsv(rows: (string | number | null)[][]): string {
  const cell = (value: string | number | null) => {
    if (value === null) return "";
    if (typeof value === "number") return String(value);
    const safe = /^[=+\-@\t\r]/.test(value) ? `'${value}` : value;
    return /[",\n\r]/.test(safe) ? `"${safe.replaceAll('"', '""')}"` : safe;
  };
  return rows.map((row) => row.map(cell).join(",")).join("\r\n");
}

export function download(name: string, content: string, type: string): void {
  // The BOM makes Excel read accents correctly.
  const url = URL.createObjectURL(new Blob([type === "text/csv" ? "\uFEFF" : "", content], { type: `${type};charset=utf-8` }));
  const link = document.createElement("a");
  link.href = url;
  link.download = name;
  link.click();
  URL.revokeObjectURL(url);
}
