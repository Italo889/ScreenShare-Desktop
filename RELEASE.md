## ScreenShare Desktop 0.1.0 beta 3 · 29/12/2026

Já usa o app? Pare a transmissão, clique em **Buscar atualizações** e confirme. O app verifica a assinatura e reinicia. A cópia anterior fica em `.bak`.

Para o primeiro uso, baixe apenas **ScreenShare.exe** e salve em uma pasta com permissão de gravação. O arquivo `.sig` é usado pelo atualizador. O EXE já inclui os componentes necessários do OBS, .NET e Visual C++.

### Novidades

- Nova interface com ícone próprio, painel de configuração e indicadores de resolução, FPS e bitrate.
- O link da sala pode ser reutilizado por até 24 horas na mesma pasta do app. **Novo link** gera outro endereço para as próximas transmissões.
- A opção **Qualidade no navegador** envia três resoluções para o espectador escolher. Ela começa desligada e usa mais upload e processamento.
- Em uma camada, o app tenta codificar o vídeo diretamente na GPU com NVIDIA NVENC, AMD AMF ou Intel Quick Sync. Se necessário, tenta o modo de compatibilidade e pode usar x264 na CPU.
- O perfil inicial considera memória, processador e memória de vídeo. Todos os perfis de 720p30 a 1080p60 continuam disponíveis.

### Correções

- O app reconhece a mesma janela quando o título muda entre a seleção e o início do teste. Continua verificando a identidade da janela e do processo.
- O motor aguarda a liberação das fontes de captura antes de encerrar o OBS.
- O cabeçalho mostra somente a versão do aplicativo.

### Limites desta beta

A GPU direta funciona com uma camada. As três resoluções usam o modo de compatibilidade. Em PCs modestos, comece com **720p30** e mantenha **Qualidade no navegador** desligada. AMD, Intel e a troca de qualidade no site ainda precisam de validação em uso real.

Requer Windows 10 ou 11 x64 com Direct3D 11 e driver de vídeo compatível. Para áudio por aplicativo, prefira Windows 11. A transmissão usa a cota do Cloudflare SFU. O executável não possui assinatura Authenticode do Windows.

Ao enviar feedback, informe o modelo da GPU, a resolução, o FPS mostrado no teste e se a opção **Qualidade no navegador** estava ligada. Não compartilhe o link da sala nem a pasta `.local`.

[Histórico de mudanças](https://github.com/Italo889/ScreenShare-Desktop/blob/v0.1.0-beta.3/CHANGELOG.md) · [Instruções](https://github.com/Italo889/ScreenShare-Desktop/blob/v0.1.0-beta.3/README.md) · [Código GPLv3 e componentes de terceiros](https://github.com/Italo889/ScreenShare-Desktop/blob/v0.1.0-beta.3/COMPONENTS.md)
