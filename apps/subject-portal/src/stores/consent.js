// eConsent review, comprehension check, signature and protocol re-consent.
import { defineStore } from "pinia";

export const useConsentStore = defineStore("consent", {
  state: () => ({
    consentLanguage: "en",
    consentActiveStep: 1,
    consentSupportedLocales: ["en", "es", "nl", "fr"],
    consentLanguageAnnouncement: "",
    consentPassed: false,
    consentComprehensionToken: null,
    consentSigned: false,
    consentSignedReceipt: null,
    consentContent: null,
    consentCheck: null,
    pendingReconsent: null,
    reconsentModalOpen: false,
    reconsentModalError: "",
    reconsentForm: {
      username: "",
      password: "",
      reason: "Protocol Amendment Re-Consent Acknowledgment",
      customReason: "",
    },
    reconsentComprehensionAnswers: {},
    consentLivenessToken: null,
    consentLivenessExpiresAt: null,
    livenessVerified: false,
  }),
});
