export interface AllowedFileTypeSpec {
  label: string;
  extensions: readonly string[];
  mimeTypes: readonly string[];
}

export const ALLOWED_UPLOAD_FILE_TYPES: readonly AllowedFileTypeSpec[] = [
  {
    label: "PDF",
    extensions: [".pdf"],
    mimeTypes: ["application/pdf"],
  },
  {
    label: "DOCX",
    extensions: [".docx"],
    mimeTypes: [
      "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    ],
  },
  {
    label: "JPG",
    extensions: [".jpg", ".jpeg"],
    mimeTypes: ["image/jpeg"],
  },
  {
    label: "PNG",
    extensions: [".png"],
    mimeTypes: ["image/png"],
  },
];

export const ALLOWED_FILE_TYPE_LABELS = ALLOWED_UPLOAD_FILE_TYPES.map(
  (t) => t.label
).join(", ");

export const ALLOWED_FILE_EXTENSIONS = ALLOWED_UPLOAD_FILE_TYPES.flatMap(
  (t) => t.extensions
);

export const ALLOWED_FILE_MIME_TYPES = ALLOWED_UPLOAD_FILE_TYPES.flatMap(
  (t) => t.mimeTypes
);

export const ALLOWED_FILE_INPUT_ACCEPT = [
  ...ALLOWED_FILE_EXTENSIONS,
  ...ALLOWED_FILE_MIME_TYPES,
].join(",");

export type ClientFileValidationResult =
  | { valid: true }
  | { valid: false; message: string };

function getNormalizedExtension(fileName: string): string {
  const lastDot = fileName.lastIndexOf(".");
  if (lastDot < 0 || lastDot === fileName.length - 1) {
    return "";
  }
  return fileName.slice(lastDot).trim().toLowerCase();
}

function normalizeMimeType(mimeType: string): string {
  const semicolonIndex = mimeType.indexOf(";");
  const mediaType =
    semicolonIndex >= 0 ? mimeType.slice(0, semicolonIndex) : mimeType;
  return mediaType.trim().toLowerCase();
}

export function validateClientSelectedFile(
  file: File
): ClientFileValidationResult {
  const ext = getNormalizedExtension(file.name);
  if (!ext) {
    return {
      valid: false,
      message: `Unsupported file type. Allowed formats: ${ALLOWED_FILE_TYPE_LABELS}.`,
    };
  }

  const matchedSpec = ALLOWED_UPLOAD_FILE_TYPES.find((spec) =>
    spec.extensions.includes(ext)
  );
  if (!matchedSpec) {
    return {
      valid: false,
      message: `File extension '${ext}' is not supported. Allowed formats: ${ALLOWED_FILE_TYPE_LABELS}.`,
    };
  }

  const normalizedMime = normalizeMimeType(file.type || "");
  if (normalizedMime && !matchedSpec.mimeTypes.includes(normalizedMime)) {
    return {
      valid: false,
      message: `Content type '${normalizedMime}' is not valid for ${matchedSpec.label} files (${ext}). Allowed formats: ${ALLOWED_FILE_TYPE_LABELS}.`,
    };
  }

  return { valid: true };
}
