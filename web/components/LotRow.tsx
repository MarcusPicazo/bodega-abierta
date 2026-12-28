import Link from "next/link";
import { expiryText, formatQuantity } from "@/lib/format";
import type { Lot, Product, StorageLocation } from "@/lib/types";
import { DayTag } from "./ui";

export function LotRow({ lot, product, location, pending = 0 }: { lot: Lot; product?: Product; location?: StorageLocation; pending?: number }) {
  return (
    <Link href={`/inventario/lote?id=${lot.id}`} className="flex min-h-[76px] overflow-hidden rounded-xl border-[1.5px] border-line bg-white">
      <DayTag expiresOn={lot.expiresOn} />
      <span className="flex min-w-0 flex-1 items-center justify-between gap-3 px-4 py-2.5">
        <span className="min-w-0">
          <span className="block text-[17px] font-semibold leading-tight">{product?.name ?? "Producto"}</span>
          <span className="mt-0.5 block text-[15px] text-quiet">
            {location ? `${location.code}, ` : ""}
            {expiryText(lot.expiresOn).toLowerCase()}
          </span>
        </span>
        <span className="shrink-0 text-right text-[17px] font-bold">{formatQuantity(lot.quantityOnHand + pending, lot.unit)}</span>
      </span>
    </Link>
  );
}
