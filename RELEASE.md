## ScreenShare Desktop 0.1.0 beta 4 · 29/12/2026

**Já usa o aplicativo?** Encerre a transmissão e clique em **Buscar atualizações**. O app verifica a assinatura, reinicia e mantém a versão anterior em `.bak`.

**Primeiro acesso** — [Baixe apenas o ScreenShare.exe](https://github.com/Italo889/ScreenShare-Desktop/releases/download/v0.1.0-beta.4/ScreenShare.exe). Salve em uma pasta com permissão de gravação e abra o arquivo. O app é portátil e extrai suas bibliotecas em `.local`. Não precisa instalar OBS ou .NET. O arquivo `.sig` é para o atualizador.

### Novidades

- A aba **Assistir** abre a transmissão no próprio app. Cole o link do ScreenShare ou o código completo após o `#` e clique em **Entrar na sala**.
- Controle o volume, silencie o áudio ou use **F11** para alternar a tela cheia. Quando a sala oferece várias camadas, você pode escolher a qualidade.
- O player tenta decodificar H.264 na GPU via Direct3D 11 e usa a CPU se a aceleração estiver indisponível ou falhar. O indicador **H.264 GPU** ou **H.264 CPU** mostra qual caminho está ativo.
- O **Modo leve** prefere a camada média quando disponível e limita a exibição a 720p e 30 FPS. Se o transmissor enviar apenas uma camada, o app ainda precisa decodificar a resolução original.

### Limites desta beta

Você pode assistir ou transmitir, uma função por vez. O player foi testado localmente com vídeo sintético e uma GTX 1660 SUPER. Ainda faltam testes com salas reais, AMD, Intel e vídeo integrado. Em máquinas sem aceleração de exibição, o FPS pode ficar abaixo de 30.

Requer Windows 10 ou 11 x64 com Direct3D 11 e driver compatível. O EXE usa uma assinatura própria para as atualizações e não tem assinatura Authenticode do Windows.

Para relatar problemas, informe o modelo da GPU, a resolução, o FPS, o indicador de decodificação e se usou o modo leve. Preserve a privacidade da sala e evite compartilhar o link, o código ou a pasta `.local`.

[Histórico de mudanças](https://github.com/Italo889/ScreenShare-Desktop/blob/v0.1.0-beta.4/CHANGELOG.md) · [Instruções](https://github.com/Italo889/ScreenShare-Desktop/blob/v0.1.0-beta.4/README.md) · [Código GPLv3 e componentes de terceiros](https://github.com/Italo889/ScreenShare-Desktop/blob/v0.1.0-beta.4/COMPONENTS.md)
