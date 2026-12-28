// Contracts of the .NET API (src/BodegaAbierta.Application/**). Enums travel as their names.

export type Role = "Warehouse" | "Coordinator" | "Donor";
export type Unit = "Kilogram" | "Unit";
export type LotStatus = "Available" | "Reserved" | "Distributed" | "Discarded";
export type MovementType = "Intake" | "Allocation" | "Release" | "Adjustment" | "Waste" | "Transfer";
export type DonorType = "Individual" | "Business" | "Government" | "NonProfit";
export type BeneficiaryType = "Household" | "Organization";
export type StorageType = "Dry" | "Refrigerated" | "Frozen";
export type ProductCategory =
  | "Other"
  | "Grains"
  | "FruitsAndVegetables"
  | "Dairy"
  | "MeatAndFish"
  | "Canned"
  | "Bakery"
  | "Beverages"
  | "Hygiene";
export type DistributionStatus = "Scheduled" | "PickedUp" | "Cancelled";
export type PolicyStatus = "Draft" | "PendingApproval" | "Active" | "Retired";
export type RuleType = "FefoAllocation" | "ExpiryAlert" | "PickupWindow" | "BeneficiaryLimit" | "DonorDropOffHours";

export interface User {
  id: string;
  foodBankId: string;
  email: string;
  displayName: string;
  role: Role;
  isActive: boolean;
  createdAt: string;
  lastLoginAt: string | null;
  donorId: string | null;
}

export interface TokenResponse {
  accessToken: string;
  accessTokenExpiresAt: string;
  refreshToken: string;
  refreshTokenExpiresAt: string;
  user: User;
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface FoodBank {
  id: string;
  name: string;
}

export interface Donor {
  id: string;
  name: string;
  type: DonorType;
  email: string | null;
  phone: string | null;
  isActive: boolean;
  version: string;
}

export interface Product {
  id: string;
  name: string;
  category: ProductCategory;
  unit: Unit;
  isPerishable: boolean;
  version: string;
}

export interface StorageLocation {
  id: string;
  code: string;
  name: string;
  storageType: StorageType;
}

export interface Beneficiary {
  id: string;
  name: string;
  type: BeneficiaryType;
  phone: string | null;
  isActive: boolean;
  version: string;
}

export interface Lot {
  id: string;
  productId: string;
  donationIntakeId: string;
  storageLocationId: string;
  initialQuantity: number;
  quantityOnHand: number;
  unit: Unit;
  expiresOn: string | null;
  status: LotStatus;
  receivedAt: string;
  version: string;
}

export interface Movement {
  id: string;
  type: MovementType;
  quantity: number;
  actor: string;
  occurredAt: string;
  reason: string | null;
}

export interface Ledger {
  inventoryLotId: string;
  unit: Unit;
  ledgerBalance: number;
  isConsistent: boolean;
  movements: Movement[];
}

export interface PickupSlot {
  id: string;
  startsAt: string;
  endsAt: string;
  capacity: number;
  reservedCount: number;
}

export interface Allocation {
  inventoryLotId: string;
  productId: string;
  unit: Unit;
  quantity: number;
}

export interface DistributionSummary {
  id: string;
  beneficiaryId: string;
  beneficiaryName: string;
  pickupSlotId: string;
  scheduledFor: string;
  status: DistributionStatus;
  allocations: Allocation[];
}

export interface Distribution {
  id: string;
  beneficiaryId: string;
  scheduledFor: string;
  status: DistributionStatus;
  createdAt: string;
  allocations: Allocation[];
}

export interface Violation {
  ruleType: RuleType | null;
  code: string;
  severity: "Error" | "Warning";
  message: string;
  lineIndex: number | null;
}

export interface Evaluation {
  allowed: boolean;
  policySetVersion: number | null;
  violations: Violation[];
  allocation: { lineIndex: number; productId: string; inventoryLotId: string; quantity: number; expiresOn: string | null }[];
}

export interface PolicyRule {
  id: string;
  type: RuleType;
  parameters: Record<string, unknown>;
}

export interface PolicySet {
  id: string;
  version: number;
  description: string | null;
  status: PolicyStatus;
  createdBy: string;
  submittedBy: string | null;
  submittedAt: string | null;
  approvedAt: string | null;
  rejectionReason: string | null;
  rules: PolicyRule[];
  rowVersion: string;
}

export interface Factors {
  kilogramsPerRation: number;
  co2eKgPerKgFood: number;
}

export interface ImpactReport {
  from: string;
  to: string;
  kilogramsRescued: number;
  kilogramsDistributed: number;
  kilogramsWasted: number;
  wastePercent: number | null;
  unitsRescued: number;
  unitsDistributed: number;
  unitsWasted: number;
  rationsEquivalent: number;
  co2eAvoidedKg: number;
  factors: Factors;
}

export interface DonorPortal {
  donorName: string;
  from: string;
  to: string;
  kilogramsDonated: number;
  unitsDonated: number;
  rationsEquivalent: number;
  co2eAvoidedKg: number;
  factors: Factors;
  donations: { id: string; receivedAt: string; lines: { productName: string; quantity: number; unit: Unit }[] }[];
}

export interface IntakePayload {
  id: string;
  donorId: string;
  receivedBy: string;
  receivedAt: string;
  notes: string | null;
  lines: { productId: string; storageLocationId: string; quantity: number; expiresOn: string | null }[];
}

export interface MovementPayload {
  clientMovementId: string;
  inventoryLotId: string;
  type: "Waste" | "Allocation" | "Adjustment";
  quantity: number;
  occurredAt: string;
  beneficiaryId: string | null;
  reason: string | null;
}

export interface SyncResponse {
  results: {
    clientMovementId: string;
    outcome: "Applied" | "Duplicate" | "Rejected";
    code: string | null;
    message: string | null;
    inventoryLotId: string;
    quantityOnHand: number | null;
  }[];
  lotsInConflict: string[];
}
