import type { ClientOrganisation } from "./types";

export const INITIAL_ORGANISATIONS: ClientOrganisation[] = [
  {
    id: "f1a23456-1111-2222-3333-000000000001",
    clientCode: "CLI-0018",
    name: "Ceylon Exports (Pvt) Ltd",
    city: "Colombo",
    clientType: "Enterprise",
    primaryContact: "Nimali Perera",
    contactEmail: "nimali@example.com",
    phoneNumber: "+94 11 234 5678",
    businessRegistrationNumber: "PV 123456",
    businessAddress: "42 Marine Drive, Colombo 03",
    activeCasesCount: 1,
    casesSummary: "1 active",
    status: "Active",
    linkedCases: [
      {
        id: "case-018",
        organisationId: "f1a23456-1111-2222-3333-000000000001",
        caseNumber: "OBF-2026-018",
        title: "Enterprise Statutory KYC & Compliance Onboarding",
        status: "Active",
        progressPercentage: 67,
        reviewerName: "Kasun Jayawardena",
        targetCompletionDate: "2026-12-05",
      },
    ],
  },
  {
    id: "f1a23456-1111-2222-3333-000000000002",
    clientCode: "CLI-0017",
    name: "Lanka Foods",
    city: "Kandy",
    clientType: "SME",
    primaryContact: "Dilan Fernando",
    contactEmail: "dilan@lankafoods.lk",
    phoneNumber: "+94 81 223 4567",
    businessRegistrationNumber: "PV 987654",
    businessAddress: "15 Peradeniya Road, Kandy",
    activeCasesCount: 2,
    casesSummary: "2 active",
    status: "Active",
    linkedCases: [
      {
        id: "case-017a",
        organisationId: "f1a23456-1111-2222-3333-000000000002",
        caseNumber: "OBF-2026-017A",
        title: "SME Fast-Track Supplier Documentation",
        status: "Active",
        progressPercentage: 45,
        reviewerName: "Amara Silva",
        targetCompletionDate: "2026-11-28",
      },
      {
        id: "case-017b",
        organisationId: "f1a23456-1111-2222-3333-000000000002",
        caseNumber: "OBF-2026-017B",
        title: "Export Quality & Standard Certification Verification",
        status: "Active",
        progressPercentage: 80,
        reviewerName: "Kasun Jayawardena",
        targetCompletionDate: "2026-12-10",
      },
    ],
  },
  {
    id: "f1a23456-1111-2222-3333-000000000003",
    clientCode: "CLI-0016",
    name: "Oceanic Partners",
    city: "Galle",
    clientType: "Partner",
    primaryContact: "Shanika de Silva",
    contactEmail: "shanika@oceanicpartners.lk",
    phoneNumber: "+94 91 334 5678",
    businessRegistrationNumber: "PV 456123",
    businessAddress: "88 Fort Light St, Galle",
    activeCasesCount: 1,
    casesSummary: "1 active",
    status: "Active",
    linkedCases: [
      {
        id: "case-016",
        organisationId: "f1a23456-1111-2222-3333-000000000003",
        caseNumber: "OBF-2026-016",
        title: "Channel Partner Legal Agreement & NDA Vetting",
        status: "Active",
        progressPercentage: 50,
        reviewerName: "Amara Silva",
        targetCompletionDate: "2026-12-01",
      },
    ],
  },
  {
    id: "f1a23456-1111-2222-3333-000000000004",
    clientCode: "CLI-0015",
    name: "Lotus Digital",
    city: "Colombo",
    clientType: "SME",
    primaryContact: "Ruwan Jayasuriya",
    contactEmail: "ruwan@lotusdigital.lk",
    phoneNumber: "+94 11 889 0123",
    businessRegistrationNumber: "PV 321654",
    businessAddress: "120 Galle Road, Colombo 03",
    activeCasesCount: 0,
    casesSummary: "Completed",
    status: "Active",
    linkedCases: [
      {
        id: "case-015",
        organisationId: "f1a23456-1111-2222-3333-000000000004",
        caseNumber: "OBF-2026-015",
        title: "Digital Service Provider Compliance Review",
        status: "Completed",
        progressPercentage: 100,
        reviewerName: "Ravindu Fernando",
        targetCompletionDate: "2026-10-15",
      },
    ],
  },
];

export const ORGANISATIONS_STORAGE_KEY = "onboardflow_organisation_overrides";

export function readOrganisationOverrides(): ClientOrganisation[] {
  try {
    const stored = localStorage.getItem(ORGANISATIONS_STORAGE_KEY);
    if (!stored) return [];

    const parsed: unknown = JSON.parse(stored);
    if (!Array.isArray(parsed)) return [];
    return parsed as ClientOrganisation[];
  } catch {
    return [];
  }
}

export function saveOrganisationOverride(
  organisation: ClientOrganisation
): void {
  const overrides = readOrganisationOverrides();
  const existingIndex = overrides.findIndex(
    (item) => item.id === organisation.id || item.clientCode === organisation.clientCode
  );

  if (existingIndex >= 0) {
    overrides[existingIndex] = organisation;
  } else {
    overrides.push(organisation);
  }

  localStorage.setItem(ORGANISATIONS_STORAGE_KEY, JSON.stringify(overrides));
}

export function withOrganisationOverrides(
  organisations: ClientOrganisation[]
): ClientOrganisation[] {
  const overrides = readOrganisationOverrides();
  return organisations.map(
    (organisation) =>
      overrides.find(
        (override) =>
          override.id === organisation.id ||
          override.clientCode === organisation.clientCode
      ) ?? organisation
  );
}
