import { describe, expect, it } from "vitest";
import { normalize } from "@/components/Picker";
import { parseQuantity } from "@/components/QuantityInput";
import { toCsv } from "@/lib/csv";
import { describe as describeProblem } from "@/lib/errors";
import { addDays, daysUntil, expiryText, formatQuantity, localInstant, today, toInstant, urgency } from "@/lib/format";

describe("dates follow Mexico City, not the phone", () => {
  // 2026-12-28 01:30 UTC is still the evening of the 27th in Mexico City.
  const evening = new Date("2026-12-28T01:30:15Z");

  it("knows which day it is", () => expect(today(evening)).toBe("2026-12-27"));

  it("writes instants with the local day, which the API uses as the reception date", () => {
    expect(localInstant(evening)).toBe("2026-12-27T19:30:15-06:00");
    expect(Date.parse(localInstant(evening))).toBe(Date.parse("2026-12-28T01:30:15Z"));
  });

  it("writes midnight as 00, not 24", () => expect(localInstant(new Date("2026-12-28T06:00:00Z"))).toBe("2026-12-28T00:00:00-06:00"));

  it("counts days across months and years", () => {
    expect(daysUntil("2027-01-02", "2026-12-30")).toBe(3);
    expect(addDays("2026-12-31", 1)).toBe("2027-01-01");
    expect(toInstant("2026-12-31", "09:00")).toBe("2026-12-31T09:00:00-06:00");
  });
});

describe("urgency", () => {
  const from = "2026-12-28";
  it.each([
    [null, "none"], ["2026-12-27", "expired"], ["2026-12-28", "now"], ["2026-12-30", "now"], ["2026-12-31", "soon"], ["2027-01-04", "soon"], ["2027-01-05", "later"],
  ] as const)("%s is %s", (date, level) => expect(urgency(date, from)).toBe(level));

  it("says it in words", () => {
    expect(expiryText("2026-12-28", from)).toBe("Caduca hoy");
    expect(expiryText("2026-12-29", from)).toBe("Caduca mañana");
    expect(expiryText("2026-12-25", from)).toBe("Caducó hace 3 días");
  });
});

describe("quantities", () => {
  it("accepts comma or point and at most three decimals", () => {
    expect(parseQuantity("1,5", "Kilogram")).toBe(1.5);
    expect(parseQuantity(" 0.125 ", "Kilogram")).toBe(0.125);
    expect(parseQuantity("0.0005", "Kilogram")).toBeNull();
  });
  it("rejects zero, negatives, text and half pieces", () => {
    for (const text of ["", "0", "-1", "abc", "1e3"]) expect(parseQuantity(text, "Kilogram")).toBeNull();
    expect(parseQuantity("2.5", "Unit")).toBeNull();
    expect(parseQuantity("12", "Unit")).toBe(12);
  });
  it("names pieces in singular and plural", () => {
    expect(formatQuantity(1, "Unit")).toBe("1 pieza");
    expect(formatQuantity(2, "Unit")).toBe("2 piezas");
  });
});

it("search ignores accents and case", () => expect(normalize("  JAMÓN ")).toBe("jamon"));

it("CSV quotes text and disarms formulas", () => {
  expect(toCsv([["a,b", 'di "hola"', 1.5, null], ["=1+1", "-2", -2, "ok"]])).toBe('"a,b","di ""hola""",1.5,\r\n\'=1+1,\'-2,-2,ok');
});

it("API problems are explained in Spanish by their code", () => {
  expect(describeProblem(422, { code: "slot.full", detail: "The pickup slot is full." })).toBe("Ese horario ya está lleno.");
  expect(describeProblem(422, { violations: [
    { ruleType: null, code: "expiry.soon", severity: "Warning", message: "", lineIndex: 0 },
    { ruleType: null, code: "inventory.insufficient", severity: "Error", message: "", lineIndex: 0 },
  ] })).toBe("No hay suficiente existencia para esa fecha.");
});
