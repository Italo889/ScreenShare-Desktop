# Histórico de mudanças do ScreenShare Desktop

Datas de publicação no horário de Brasília.

## [0.1.0 beta 6](https://github.com/Italo889/ScreenShare-Desktop/releases/tag/v0.1.0-beta.6) · 29/12/2026

### Novidades

- Ao vivo, clique em **Código da sala** para gerar um convite de seis dígitos. Clique no número para copiá-lo e acompanhe a validade no contador.
- Na aba **Assistir**, digite o código ou cole o link. O número vale por até dez minutos e só permite assistir à transmissão atual. Se ela reiniciar, peça outro código. O vencimento do número não interrompe a reprodução em andamento.
- **Copiar link** continua disponível. O aplicativo reutiliza o endereço por até 24 horas. O link completo também funciona no navegador e nas versões anteriores.
- Os novos links ficam vinculados à identidade local do transmissor desde a criação. O convite numérico não entrega o link reutilizável. Há limites para tentativas e criação de salas.

Para usar o número, tanto quem transmite quanto quem assiste precisa da beta 6 ou mais recente. Compartilhe os convites apenas com pessoas de confiança.

## [0.1.0 beta 5](https://github.com/Italo889/ScreenShare-Desktop/releases/tag/v0.1.0-beta.5) · 29/12/2026

### Novidades

- Na primeira abertura, o app cria um atalho **ScreenShare P2P** no menu Iniciar do usuário quando a pasta permite. O atalho aponta para o EXE que você abriu. Mantenha o arquivo em uma pasta fixa. O app continua portátil e não inicia com o Windows.
- **Copiar link** permanece no mesmo lugar durante a transmissão e a reconexão. O botão copia a sala em uso mesmo se o prazo para reutilizar o endereço vencer durante a partida.
- O volume aceita clique direto na barra e ajustes de 5 pontos por passo da roda do mouse. Os controles do player se adaptam a janelas menores.
- As abas **Transmitir** e **Assistir** ganharam mais espaço. O botão de parar identifica se há um teste ou uma transmissão em andamento.

Para assistir, cole o link completo ou a parte após o `#`. Convites de seis dígitos ainda não estão disponíveis.

## [0.1.0 beta 4](https://github.com/Italo889/ScreenShare-Desktop/releases/tag/v0.1.0-beta.4) · 29/12/2026

### Novidades

- A aba **Assistir** abre a transmissão no próprio app. Cole o link do ScreenShare ou o código completo após o `#` e clique em **Entrar na sala**.
- Controle o volume, silencie o áudio ou use **F11** para alternar a tela cheia. Quando a sala oferece várias camadas, você pode escolher a qualidade.
- O player tenta decodificar H.264 na GPU via Direct3D 11 e usa a CPU se a aceleração estiver indisponível ou falhar. O indicador **H.264 GPU** ou **H.264 CPU** mostra qual caminho está ativo.
- O **Modo leve** prefere a camada média quando disponível e limita a exibição a 720p e 30 FPS. Se o transmissor enviar apenas uma camada, o app ainda precisa decodificar a resolução original.

### Limites desta beta

Você pode assistir ou transmitir, uma função por vez. O player foi testado localmente com vídeo sintético e uma GTX 1660 SUPER. Ainda faltam testes com salas reais, AMD, Intel e vídeo integrado. Em máquinas sem aceleração de exibição, o FPS pode ficar abaixo de 30.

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
