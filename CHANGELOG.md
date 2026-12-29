# Histórico de mudanças do ScreenShare Desktop

Datas de publicação no horário de Brasília.

## [0.1.0 beta 3](https://github.com/Italo889/ScreenShare-Desktop/releases/tag/v0.1.0-beta.3) · 29/12/2026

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

## [0.1.0 beta 2](https://github.com/Italo889/ScreenShare-Desktop/releases/tag/v0.1.0-beta.2) · 29/12/2026

- O download passou a incluir os componentes do OBS, do FFmpeg e do Visual C++ em um único executável. O usuário deixou de precisar instalar o OBS.
- O app passou a preparar e verificar as bibliotecas de captura na pasta local na primeira utilização.

## [0.1.0 beta 1](https://github.com/Italo889/ScreenShare-Desktop/releases/tag/v0.1.0-beta.1) · 28/12/2026

- Primeira versão para Windows x64 com captura de janela pelo OBS instalado e codificação NVIDIA NVENC.
- Áudio opcional do aplicativo, perfis de 720p30 a 1080p60 e bitrate adaptativo.
- Teste local, compartilhamento por link, tentativas de reconexão e atualizador com verificação de assinatura.
