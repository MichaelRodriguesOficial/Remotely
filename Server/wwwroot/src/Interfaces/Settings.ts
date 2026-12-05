/** Preferências do técnico guardadas no navegador. As permissões da sessão não ficam aqui: vêm do servidor a cada sessão. */
export interface Settings {
    DisplayName: string;
    /** Copiar e colar automático entre o navegador e o computador remoto (padrão: ligado). */
    ClipboardSync?: boolean;
    /** Barra de ferramentas recolhida. */
    ToolbarCollapsed?: boolean;
    /** Vídeo H.264 no acesso remoto (experimental, desligado por padrão). */
    VideoH264?: boolean;
}