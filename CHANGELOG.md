# Histórico de mudanças do ScreenShare Desktop

Datas de publicação no horário de Brasília.

## [0.1.0 beta 9](https://github.com/Italo889/ScreenShare-Desktop/releases/tag/v0.1.0-beta.9) · 31/12/2026

### Os mascotes do ScreenShare

- Dois robôs com controles e fones de ouvido dão as boas-vindas nas abas **Transmitir** e **Assistir**.
- A janela de atualização ganhou a mesma ilustração, com espaço para os dois mascotes, do início da busca à conclusão do download.
- A imagem é estática e vem incluída no aplicativo. A captura, a transmissão e a reprodução continuam com as mesmas configurações.

Na beta 8, o aviso automático ainda mostra a paisagem. Os mascotes aparecem depois que o app reinicia na beta 9.

## [0.1.0 beta 8](https://github.com/Italo889/ScreenShare-Desktop/releases/tag/v0.1.0-beta.8) · 31/12/2026

### Busca automática de atualizações

- O ScreenShare verifica atualizações em segundo plano uma vez por abertura. Se houver uma nova versão, o aviso aguarda a janela principal estar em primeiro plano e sem teste, transmissão ou reprodução em andamento.
- Se o app já estiver atualizado ou a consulta falhar, a busca automática fica em silêncio. Ao escolher **Agora não**, você adia o aviso até a próxima abertura.
- **Buscar atualizações** continua disponível. A consulta manual tem prioridade e evita que o mesmo aviso apareça duas vezes. O download e a reinicialização dependem de confirmação.

Na beta 7, clique em **Buscar atualizações** e depois em **Baixar e reiniciar** para receber a beta 8. A busca automática passa a funcionar depois dessa atualização.

## [0.1.0 beta 7](https://github.com/Italo889/ScreenShare-Desktop/releases/tag/v0.1.0-beta.7) · 31/12/2026

### Transmissão e desempenho

- **GPU nas três qualidades** permite enviar três resoluções diretamente a partir das texturas da GPU. Para testar, ative a opção na engrenagem, marque **Qualidade no navegador** e clique em **Testar neste PC**. Confira o indicador **GPU ×3**. O modo compatível continua como padrão e pode ser retomado automaticamente se o caminho direto falhar.
- Ajustamos o buffer do NVENC para reduzir os picos de bitrate e a temporização do envio para recuperar a qualidade após oscilações. Corrigimos a negociação de larguras ímpares nas camadas menores do perfil 720p e isolamos a retomada de cada camada por quadro-chave.
- **Escolha automática do perfil** considera o hardware e, quando disponível, a estimativa de upload de uma sessão recente. **Detalhes em movimento** oferece ajustes opcionais de nitidez e codificação. Em PCs modestos, comece com uma camada em 720p30.
- O painel **Estatísticas** mostra resolução, bitrate, FPS, latência, perdas e indicadores de sobrecarga ou congelamentos quando disponíveis. O relatório técnico pode ser copiado sem incluir o código ou o link da sala. O aplicativo não envia o relatório automaticamente.

### Player e preferências

- Use duplo clique ou F11 para tela cheia. **Ctrl + Shift + P** alterna a janela flutuante redimensionável. **Esc** permite voltar.
- A engrenagem permite personalizar atalhos e o comportamento ao minimizar. Por padrão, o aplicativo fica na bandeja do Windows. Clique no ícone perto do relógio para restaurá-lo.
- O app lembra som, qualidade, volume, modo leve e outras preferências na mesma pasta. Por privacidade, selecione a janela de captura sempre que abrir o app.
- A tela de transmissão inclui a contagem de espectadores e um aviso nos últimos 15 minutos de cota quando o serviço fornece o saldo.

### Atualizador

- Nova janela escura com texto de alto contraste, versão atual e nova, tamanho, progresso em MB e porcentagem. É possível adiar, cancelar o download ou tentar novamente.
- A assinatura e a versão do arquivo são conferidas antes da troca. O app preserva a versão anterior em `.bak` e tenta restaurá-la se a nova falhar ao iniciar.

### Recursos que dependem do servidor

O cliente inclui **Aprovar espectadores** e **P2P ao atingir a cota**, ambos experimentais e desligados por padrão. Esta publicação não ativa esses recursos no servidor. Deixe-os desligados para o teste normal. Se a aprovação for solicitada e o servidor não a confirmar, a sala não abre. O P2P requer aprovação, uma camada e um espectador pelo link completo. Nessa conexão o outro computador pode ver seu IP.

### Limites dos testes

A validação incluiu NVENC na GTX 1660 SUPER, cenas sintéticas e testes locais com jogos. No ensaio de 120 s com envio limitado a 8 Mbps, o vídeo voltou a superar 90% do bitrate anterior cerca de 2 s após a liberação e sustentou esse nível nos 3 s seguintes. A fila descartou pacotes. Esse teste mediu a saída do transmissor. Ainda falta validar a recepção em sala real, a nitidez em movimento, AMD, Intel e vídeo integrado.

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
