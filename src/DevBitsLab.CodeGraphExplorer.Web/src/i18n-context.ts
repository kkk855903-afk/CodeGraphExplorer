import {
  createContext,
  useContext,
} from "react";

export type Language = "en" | "zh-CN";
type Parameters = Record<string, string | number>;
export type Translate = (message: string, parameters?: Parameters) => string;

export interface I18nValue {
  language: Language;
  setLanguage(language: Language): void;
  t: Translate;
}

export const I18nContext = createContext<I18nValue>({
  language: "en",
  setLanguage: () => undefined,
  t: (message, parameters) => interpolate(message, parameters),
});

export function useI18n() {
  return useContext(I18nContext);
}

export function interpolate(message: string, parameters?: Parameters) {
  if (!parameters) return message;
  return message.replace(/\{(\w+)\}/g, (match, key: string) =>
    parameters[key] === undefined ? match : String(parameters[key]));
}
