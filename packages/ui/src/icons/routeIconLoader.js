import { defineAsyncComponent, shallowRef } from "vue";
import { isClinicalRouteIconName } from "./iconNames.js";
import { registerClinicalRouteIconResolver } from "./renderClinicalIconSvg.js";

const loadedRouteIcons = shallowRef(null);
let routeIconsPromise = null;
const asyncRouteIconCache = new Map();

export function loadClinicalRouteIcons() {
  if (!routeIconsPromise) {
    routeIconsPromise = import("./routeIcons.js").then((mod) => {
      loadedRouteIcons.value = mod.CLINICAL_ROUTE_ICONS;
      registerClinicalRouteIconResolver((name) =>
        isClinicalRouteIconName(name)
          ? mod.CLINICAL_ROUTE_ICONS[name]
          : undefined
      );
      return mod;
    });
  }
  return routeIconsPromise;
}

if (!import.meta.env.PROD) {
  void loadClinicalRouteIcons();
}

export function getLazyClinicalRouteIcon(name) {
  if (loadedRouteIcons.value && loadedRouteIcons.value[name]) {
    return loadedRouteIcons.value[name];
  }
  let cached = asyncRouteIconCache.get(name);
  if (!cached) {
    cached = defineAsyncComponent(() =>
      loadClinicalRouteIcons().then((mod) => mod.CLINICAL_ROUTE_ICONS[name])
    );
    asyncRouteIconCache.set(name, cached);
  }
  return cached;
}
