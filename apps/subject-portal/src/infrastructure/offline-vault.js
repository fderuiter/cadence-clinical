// AES-256-GCM offline vault helpers, persisted PIN lockout state, and participant DB destruction.
import { decryptAESGCM, encryptAESGCM } from "ui/signing";

const vaultEncoder = new TextEncoder();

export async function encryptVaultItem(prefix, item, cryptoKey) {
  const aad = vaultEncoder.encode(`${prefix}:${item.id}`);
  const payload = await encryptAESGCM(item, cryptoKey, 1, aad);
  return { id: item.id, encrypted: true, payload };
}

export async function decryptVaultItem(prefix, record, cryptoKey) {
  if (
    !record ||
    record.encrypted !== true ||
    typeof record.payload !== "string"
  ) {
    return null;
  }
  try {
    const aad = vaultEncoder.encode(`${prefix}:${record.id}`);
    return await decryptAESGCM(record.payload, cryptoKey, 1, aad);
  } catch {
    return null;
  }
}

const submissionFieldAad = (field, sequenceNumber) =>
  vaultEncoder.encode(`submission:${sequenceNumber}:${field}`);

export function sealSubmissionField(field, sequenceNumber, value, cryptoKey) {
  return encryptAESGCM(
    value ?? null,
    cryptoKey,
    1,
    submissionFieldAad(field, sequenceNumber)
  );
}

export async function openSubmissionField(
  field,
  sequenceNumber,
  sealed,
  cryptoKey
) {
  if (typeof sealed !== "string") return null;
  return decryptAESGCM(
    sealed,
    cryptoKey,
    1,
    submissionFieldAad(field, sequenceNumber)
  );
}

/**
 * Removes resolved answers that earlier builds wrote to `submissions` without
 * encryption. The participant's own answers stay in the record, encrypted, and
 * the server holds the resolved version. Never throws: a device that cannot be
 * cleaned must still open its queue.
 */
export function scrubPlaintextResolvedAnswers(db) {
  try {
    const store = db
      .transaction("submissions", "readwrite")
      .objectStore("submissions");
    const req = store.getAll();
    req.onsuccess = () => {
      for (const record of req.result) {
        const { resolved_answers: resolved } = record;
        if (resolved && typeof resolved === "object") {
          store.put({ ...record, resolved_answers: null });
        }
      }
    };
  } catch (err) {
    console.warn("Could not clean earlier resolved answers:", err);
  }
}

export async function saveEncryptedVaultCollection(
  storeName,
  prefix,
  items,
  { getActiveCryptoKey, openDatabase, clearBeforePut = false }
) {
  const cryptoKey = await getActiveCryptoKey();
  if (!cryptoKey) {
    return false;
  }
  try {
    const plainItems = JSON.parse(JSON.stringify(items || []));
    const encryptedRecords = await Promise.all(
      plainItems
        .filter((item) => item && item.id !== undefined)
        .map((item) => encryptVaultItem(prefix, item, cryptoKey))
    );
    const db = await openDatabase();
    await new Promise((resolve, reject) => {
      const tx = db.transaction(storeName, "readwrite");
      const store = tx.objectStore(storeName);
      if (clearBeforePut) {
        store.clear();
      }
      for (const record of encryptedRecords) {
        store.put(record);
      }
      tx.oncomplete = () => resolve();
      /* v8 ignore start */
      tx.onerror = () => reject(tx.error);
      /* v8 ignore stop */
    });
    return true;
  } catch (err) {
    /* v8 ignore start */
    console.error(`Failed to save ${storeName} to IndexedDB:`, err);
    return false;
    /* v8 ignore stop */
  }
}

export async function getEncryptedVaultCollection(
  storeName,
  prefix,
  { getActiveCryptoKey, openDatabase }
) {
  const cryptoKey = await getActiveCryptoKey();
  if (!cryptoKey) {
    return [];
  }
  try {
    const db = await openDatabase();
    const rawRecords = await new Promise((resolve, reject) => {
      const tx = db.transaction(storeName, "readonly");
      const req = tx.objectStore(storeName).getAll();
      req.onsuccess = () => resolve(req.result || []);
      /* v8 ignore start */
      req.onerror = () => reject(req.error);
      /* v8 ignore stop */
    });
    const decrypted = await Promise.all(
      rawRecords.map((rec) => decryptVaultItem(prefix, rec, cryptoKey))
    );
    return decrypted.filter(Boolean);
  } catch (err) {
    /* v8 ignore start */
    console.error(`Failed to retrieve ${storeName} from IndexedDB:`, err);
    return [];
    /* v8 ignore stop */
  }
}

export async function getEncryptedVaultRecord(
  storeName,
  prefix,
  id,
  { getActiveCryptoKey, openDatabase }
) {
  const cryptoKey = await getActiveCryptoKey();
  if (!cryptoKey) {
    return null;
  }
  try {
    const db = await openDatabase();
    const rawRecord = await new Promise((resolve, reject) => {
      const tx = db.transaction(storeName, "readonly");
      const req = tx.objectStore(storeName).get(id);
      req.onsuccess = () => resolve(req.result || null);
      /* v8 ignore start */
      req.onerror = () => reject(req.error);
      /* v8 ignore stop */
    });
    return await decryptVaultItem(prefix, rawRecord, cryptoKey);
  } catch (err) {
    /* v8 ignore start */
    console.error(`Failed to retrieve ${prefix} ${id} from IndexedDB:`, err);
    return null;
    /* v8 ignore stop */
  }
}

export async function readPinLockoutState(openDatabase, userId) {
  try {
    const db = await openDatabase(userId);
    return await new Promise((resolve, reject) => {
      const tx = db.transaction("config", "readonly");
      const req = tx.objectStore("config").get("pin_lockout_state");
      req.onsuccess = () => {
        const value = req.result?.value;
        resolve({
          failedAttempts:
            typeof value?.failedAttempts === "number"
              ? value.failedAttempts
              : 0,
          isLockedOut: Boolean(value?.isLockedOut),
          lockedAt: value?.lockedAt || null,
        });
      };
      /* v8 ignore start */
      req.onerror = () => reject(req.error);
      /* v8 ignore stop */
    });
  } catch {
    return { failedAttempts: 0, isLockedOut: false, lockedAt: null };
  }
}

export async function writePinLockoutState(openDatabase, lockoutState, userId) {
  const db = await openDatabase(userId);
  return new Promise((resolve, reject) => {
    const tx = db.transaction("config", "readwrite");
    tx.objectStore("config").put({
      key: "pin_lockout_state",
      value: {
        failedAttempts: Number(lockoutState?.failedAttempts) || 0,
        isLockedOut: Boolean(lockoutState?.isLockedOut),
        lockedAt: lockoutState?.lockedAt || null,
      },
    });
    tx.oncomplete = () => resolve();
    /* v8 ignore start */
    tx.onerror = () => reject(tx.error);
    /* v8 ignore stop */
  });
}

export async function deletePinLockoutState(openDatabase, userId) {
  try {
    const db = await openDatabase(userId);
    return await new Promise((resolve, reject) => {
      const tx = db.transaction("config", "readwrite");
      tx.objectStore("config").delete("pin_lockout_state");
      tx.oncomplete = () => resolve();
      /* v8 ignore start */
      tx.onerror = () => reject(tx.error);
      /* v8 ignore stop */
    });
  } catch {
    // Ignore cleanup errors when database is unavailable
  }
}

export async function destroyParticipantDatabaseImpl({
  userId,
  resolveDbName,
  clearLockedOfflineData,
  clearInMemoryKey,
  closeDatabase,
  getIndexedDbRef,
}) {
  const dbName = resolveDbName(userId);
  try {
    await clearLockedOfflineData(userId);
  } catch {
    clearInMemoryKey();
  }
  closeDatabase(userId);
  const idb = getIndexedDbRef();
  if (!idb || typeof idb.deleteDatabase !== "function") {
    return false;
  }
  return new Promise((resolve) => {
    let settled = false;
    const finish = (deleted) => {
      if (!settled) {
        settled = true;
        resolve(deleted);
      }
    };
    const timer = setTimeout(() => finish(false), 500);
    try {
      const req = idb.deleteDatabase(dbName);
      req.onsuccess = () => {
        clearTimeout(timer);
        finish(true);
      };
      req.onerror = () => {
        clearTimeout(timer);
        finish(false);
      };
      req.onblocked = () => {
        clearTimeout(timer);
        finish(false);
      };
    } catch {
      clearTimeout(timer);
      finish(false);
    }
  });
}
