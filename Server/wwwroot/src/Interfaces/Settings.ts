/** Preferências do técnico guardadas no navegador. As permissões da sessão não ficam aqui: vêm do servidor a cada sessão. */
export interface Settings {
    DisplayName: string;
    /** Copiar e colar automático entre o navegador e o computador remoto (padrão: ligado). */
    ClipboardSync?: boolean;
    /** Barra de ferramentas recolhida. */
    ToolbarCollapsed?: boolean;
    /** Vídeo pela placa do computador (H.265, ou H.264 se não der). Padrão: ligado. */
    VideoH264?: boolean;
    /** Som do computador remoto. Padrão: ligado. */
    Audio?: boolean;
}