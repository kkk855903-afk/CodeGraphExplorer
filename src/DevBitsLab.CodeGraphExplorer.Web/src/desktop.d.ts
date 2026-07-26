interface Window {
  chrome?: {
    webview?: {
      postMessage(message: string): void;
      addEventListener(
        type: "message",
        listener: (event: { data: unknown }) => void,
      ): void;
      removeEventListener(
        type: "message",
        listener: (event: { data: unknown }) => void,
      ): void;
    };
  };
}
