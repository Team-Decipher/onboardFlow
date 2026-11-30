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

const DEFAULT_MAX_UPLOAD_FILE_SIZE_BYTES = 15 * 1024 * 1024;
const parsedMaxUploadBytes = Number(
  process.env.NEXT_PUBLIC_MAX_UPLOAD_FILE_SIZE_BYTES
);

export const MAX_UPLOAD_FILE_SIZE_BYTES =
  Number.isFinite(parsedMaxUploadBytes) && parsedMaxUploadBytes > 0
    ? parsedMaxUploadBytes
    : DEFAULT_MAX_UPLOAD_FILE_SIZE_BYTES;

export const MAX_UPLOAD_FILE_SIZE_LABEL = (() => {
  const bytesPerMb = 1024 * 1024;
  if (MAX_UPLOAD_FILE_SIZE_BYTES % bytesPerMb === 0) {
    return `${MAX_UPLOAD_FILE_SIZE_BYTES / bytesPerMb} MB`;
  }
  return `${Number((MAX_UPLOAD_FILE_SIZE_BYTES / bytesPerMb).toFixed(2))} MB`;
})();

export type ClientFileValidationErrorCode =
  | "unsupported_file_type"
  | "file_too_large";

export type ClientFileValidationResult =
  | { valid: true }
  | {
      valid: false;
      code: ClientFileValidationErrorCode;
      message: string;
    };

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
  if (file.size > MAX_UPLOAD_FILE_SIZE_BYTES) {
    return {
      valid: false,
      code: "file_too_large",
      message: `File size exceeds the maximum allowed limit of ${MAX_UPLOAD_FILE_SIZE_LABEL}.`,
    };
  }

  const ext = getNormalizedExtension(file.name);
  if (!ext) {
    return {
      valid: false,
      code: "unsupported_file_type",
      message: `Unsupported file type. Allowed formats: ${ALLOWED_FILE_TYPE_LABELS}.`,
    };
  }

  const matchedSpec = ALLOWED_UPLOAD_FILE_TYPES.find((spec) =>
    spec.extensions.includes(ext)
  );
  if (!matchedSpec) {
    return {
      valid: false,
      code: "unsupported_file_type",
      message: `File extension '${ext}' is not supported. Allowed formats: ${ALLOWED_FILE_TYPE_LABELS}.`,
    };
  }

  const normalizedMime = normalizeMimeType(file.type || "");
  if (normalizedMime && !matchedSpec.mimeTypes.includes(normalizedMime)) {
    return {
      valid: false,
      code: "unsupported_file_type",
      message: `Content type '${normalizedMime}' is not valid for ${matchedSpec.label} files (${ext}). Allowed formats: ${ALLOWED_FILE_TYPE_LABELS}.`,
    };
  }

  return { valid: true };
}
