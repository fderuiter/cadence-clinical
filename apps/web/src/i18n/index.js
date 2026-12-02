import { reactive, ref } from "vue";

export const SUPPORTED_LOCALES = ["en", "es", "fr", "de"];
export const DEFAULT_LOCALE = "en";

const LOCALE_LOADERS = {
  en: () => import("../locales/en.json"),
  es: () => import("../locales/es.json"),
  fr: () => import("../locales/fr.json"),
  de: () => import("../locales/de.json"),
};

const loadedLocales = new Set();
const inflightLocaleLoads = new Map();
const installedApps = new WeakSet();

export function getStoredLocale() {
  if (typeof localStorage !== "undefined") {
    const stored =
      localStorage.getItem("user_locale") || localStorage.getItem("locale");
    if (stored && SUPPORTED_LOCALES.includes(stored)) {
      return stored;
    }
  }
  return DEFAULT_LOCALE;
}

function resolveDotPath(dictionary, key) {
  if (
    !dictionary ||
    typeof dictionary !== "object" ||
    typeof key !== "string"
  ) {
    return undefined;
  }
  if (Object.prototype.hasOwnProperty.call(dictionary, key)) {
    const direct = dictionary[key];
    if (typeof direct === "string") {
      return direct;
    }
  }
  const segments = key.split(".");
  let cursor = dictionary;
  for (const segment of segments) {
    if (
      cursor == null ||
      typeof cursor !== "object" ||
      !Object.prototype.hasOwnProperty.call(cursor, segment)
    ) {
      return undefined;
    }
    cursor = cursor[segment];
  }
  return typeof cursor === "string" ? cursor : undefined;
}

function interpolateTemplate(template, params) {
  if (!params || typeof params !== "object") {
    return template;
  }
  return template.replace(/\{([a-zA-Z0-9_]+)\}/g, (match, token) => {
    if (!Object.prototype.hasOwnProperty.call(params, token)) {
      return match;
    }
    const value = params[token];
    return value === undefined || value === null ? "" : String(value);
  });
}

function isPlainParams(value) {
  return Boolean(value && typeof value === "object" && !Array.isArray(value));
}

function resolveParams(paramsOrDefault, maybeParams) {
  if (isPlainParams(paramsOrDefault)) return paramsOrDefault;
  if (isPlainParams(maybeParams)) return maybeParams;
  return undefined;
}

function lookupTemplate(messagesStore, activeLocale, fallbackLocale, key) {
  const primary = resolveDotPath(messagesStore[activeLocale], key);
  if (primary !== undefined || activeLocale === fallbackLocale) {
    return primary;
  }
  return resolveDotPath(messagesStore[fallbackLocale], key);
}

function createNativeI18n() {
  const localeRef = ref(getStoredLocale());
  const fallbackLocaleRef = ref(DEFAULT_LOCALE);
  const messagesStore = reactive({});

  function setLocaleMessage(locale, dictionary) {
    messagesStore[locale] =
      dictionary && typeof dictionary === "object" ? dictionary : {};
  }

  function getLocaleMessage(locale) {
    return messagesStore[locale] || {};
  }

  function te(key, targetLocale) {
    const active = targetLocale || localeRef.value || DEFAULT_LOCALE;
    return resolveDotPath(messagesStore[active], key) !== undefined;
  }

  function t(key, paramsOrDefault, maybeParams) {
    if (typeof key !== "string" || key.length === 0) {
      return "";
    }

    const defaultMsg =
      typeof paramsOrDefault === "string" ? paramsOrDefault : key;
    const params = resolveParams(paramsOrDefault, maybeParams);
    const activeLocale = localeRef.value || DEFAULT_LOCALE;
    const fallbackLocale = fallbackLocaleRef.value || DEFAULT_LOCALE;
    const resolved = lookupTemplate(
      messagesStore,
      activeLocale,
      fallbackLocale,
      key
    );

    return interpolateTemplate(resolved ?? defaultMsg, params);
  }

  const globalComposer = {
    locale: localeRef,
    fallbackLocale: fallbackLocaleRef,
    messages: messagesStore,
    get availableLocales() {
      return Object.keys(messagesStore);
    },
    setLocaleMessage,
    getLocaleMessage,
    t,
    te,
  };

  return {
    mode: "composition",
    global: globalComposer,
    install(app) {
      if (!app || !app.config || !app.config.globalProperties) {
        return;
      }
      app.config.globalProperties.$t = (key, ...args) =>
        globalComposer.t(key, ...args);
      app.config.globalProperties.$i18n = globalComposer;
    },
  };
}

export const i18n = createNativeI18n();

export function loadLocaleMessages(locale) {
  const targetLocale = SUPPORTED_LOCALES.includes(locale)
    ? locale
    : DEFAULT_LOCALE;
  if (loadedLocales.has(targetLocale)) {
    return Promise.resolve();
  }
  const existing = inflightLocaleLoads.get(targetLocale);
  if (existing) {
    return existing;
  }
  const loader = LOCALE_LOADERS[targetLocale];
  if (!loader) {
    return Promise.resolve();
  }
  const loadPromise = loader()
    .then((mod) => {
      const messages =
        mod && typeof mod === "object" && "default" in mod ? mod.default : mod;
      i18n.global.setLocaleMessage(targetLocale, messages || {});
      loadedLocales.add(targetLocale);
    })
    .finally(() => {
      inflightLocaleLoads.delete(targetLocale);
    });
  inflightLocaleLoads.set(targetLocale, loadPromise);
  return loadPromise;
}

export function preloadAllLocales() {
  return Promise.all(
    SUPPORTED_LOCALES.map((locale) => loadLocaleMessages(locale))
  );
}

export async function ensureI18nInstalled(app, requestedLocale) {
  const activeLocale =
    requestedLocale && SUPPORTED_LOCALES.includes(requestedLocale)
      ? requestedLocale
      : getStoredLocale();
  const localesToLoad =
    activeLocale === DEFAULT_LOCALE
      ? [DEFAULT_LOCALE]
      : [DEFAULT_LOCALE, activeLocale];
  await Promise.all(localesToLoad.map((loc) => loadLocaleMessages(loc)));
  i18n.global.locale.value = activeLocale;
  if (typeof document !== "undefined") {
    document.documentElement.lang = activeLocale;
  }
  if (app && !installedApps.has(app)) {
    app.use(i18n);
    installedApps.add(app);
  }
}

export function setGlobalLocale(locale) {
  if (!SUPPORTED_LOCALES.includes(locale)) return Promise.resolve();
  const applyLocale = () => {
    i18n.global.locale.value = locale;
    if (typeof localStorage !== "undefined") {
      localStorage.setItem("user_locale", locale);
      localStorage.setItem("locale", locale);
    }
    if (typeof document !== "undefined") {
      document.documentElement.lang = locale;
    }
  };

  if (loadedLocales.has(locale)) {
    applyLocale();
    return Promise.resolve();
  }

  applyLocale();
  return loadLocaleMessages(locale);
}

if (import.meta.env?.MODE === "test") {
  const preloadPromise = preloadAllLocales();
  if (typeof globalThis.beforeAll === "function") {
    globalThis.beforeAll(() => preloadPromise);
  }
}
