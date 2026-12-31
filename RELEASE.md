## ScreenShare Desktop 0.1.0 beta 7 · 31/12/2026

**Já usa o ScreenShare?** Encerre a transmissão ou saia da sala e clique em **Buscar atualizações**. A confirmação ainda usa o visual da versão instalada. O novo atualizador aparece a partir da beta 7.

**Primeiro acesso** — [Baixe o ScreenShare.exe para Windows x64](https://github.com/Italo889/ScreenShare-Desktop/releases/download/v0.1.0-beta.7/ScreenShare.exe). Salve em uma pasta com permissão de gravação. O app é portátil, inclui o motor de captura e dispensa instalar OBS ou .NET. O arquivo `.sig` é usado pelo atualizador.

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

Requer Windows 10 ou 11 x64 com Direct3D 11 e driver compatível. A assinatura do atualizador é própria. O EXE não possui assinatura Authenticode do Windows.

[Histórico completo](https://github.com/Italo889/ScreenShare-Desktop/blob/v0.1.0-beta.7/CHANGELOG.md) · [Instruções](https://github.com/Italo889/ScreenShare-Desktop/blob/v0.1.0-beta.7/README.md) · [Código GPLv3 e componentes](https://github.com/Italo889/ScreenShare-Desktop/blob/v0.1.0-beta.7/COMPONENTS.md)
