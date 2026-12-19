Quero que você produza o site do Ezio, meu assistente de voz pessoal, a partir de um protótipo pronto. Responda sempre em português do Brasil.

## Contexto

O Ezio tem duas partes: um programa para Windows (C#), que conversa por voz e mostra os olhos dele numa "ilha" no topo da tela, e um relógio físico (C++), com tela OLED, botões e LED RGB. O site apresenta os dois e publica a política de privacidade. Ele também será informado ao Google como página inicial e política de privacidade do aplicativo OAuth do Ezio, então tudo nele precisa ser verdadeiro.

## Leia antes de começar (não altere nada nesta pasta)

- `C:\Users\CENTI\Desktop\code\Ezio-Brain\docs\site\prototipo.html`: protótipo da página inicial. Abra no navegador e use as interações.
- `C:\Users\CENTI\Desktop\code\Ezio-Brain\docs\site\privacidade.html`: rascunho da política de privacidade.
- `C:\Users\CENTI\Desktop\code\Ezio-Brain\README.md`: fatos sobre o software e o hardware.
- `C:\Users\CENTI\Desktop\code\Ezio-Brain\src\Ezio.Ilha\Visual\Olhos.xaml.cs`: a animação original dos olhos.

## Pergunte antes de escrever código (tudo de uma vez)

1. A placa do relógio é ESP32 ou ESP8266? A documentação diz ESP8266, mas eu já falei em ESP32.
2. Tenho fotos do relógio? É de mesa ou de pulso, e quantos botões tem? O desenho do protótipo é só ilustrativo.
3. Qual e-mail de contato pode aparecer publicamente na política de privacidade?
4. Onde hospedar? Recomende uma opção gratuita com endereço próprio e estável.

## O que construir

Crie o projeto em uma pasta nova: `C:\Users\CENTI\Desktop\code\ezio-site`. Site estático, com o mínimo de dependências. Páginas:

- `/`: a página do protótipo, nesta ordem: rosto interativo, Ezio no PC com conversas simuladas, o que ele sabe fazer, o relógio interativo, como PC e relógio se conectam, o que acontece com os dados, rodapé.
- `/privacidade`: a política completa, acessível sem login e com link visível na página inicial.
- Página 404 com o Ezio confuso.

## Identidade (manter)

- A ideia central: o azul dos olhos do Ezio é o ambiente da página, e só as telas (OLED e ilha) são pretas.
- Cores: céu `#7dd3fc`, gelo `#e6f6ff`, tinta `#062033`, petróleo `#0d4a6b`, vidro `#000`. Coral `#fc8a8a` só para bravo, mudo e recusa.
- Tipos: Handjet nos títulos, Familjen Grotesk no texto. Hospede as fontes no próprio site, sem chamar o Google Fonts.
- O rosto é o elemento principal: pixels em grade regular, olhos que seguem o cursor, piscam e mudam de expressão, com as formas de `Olhos.xaml.cs`.
- Não use: gradientes decorativos, grades de cartões iguais, rótulos em maiúsculas acima dos títulos, setas em botões, nem animação de entrada em cada seção.
- Não use imagens, símbolos ou referências de Assassin's Creed, nem logotipos do Google, da Anthropic ou da Microsoft.

## O que melhorar em relação ao protótipo

- Ilustração do relógio mais rica e fiel ao aparelho real, com as fotos se eu enviar. Cada peça (tela, botões, LED, placa) deve ser identificável no desenho.
- Ao tocar a tela no celular, os olhos acompanham o dedo.
- Ícone do site e imagem de compartilhamento com os olhos do Ezio.

## Regras de conteúdo

- Só afirme o que estiver no README ou que eu confirmar. Não invente números, depoimentos, preço nem data.
- Deixe claro que é um projeto pessoal, sem cadastro, e que as conversas do site são simulações com dados inventados.
- Na política, confira cada afirmação no código do Ezio-Brain. Se algo não bater, me avise em vez de ajustar por conta própria. Preencha a data e o contato só com o que eu informar.
- Não use meus compromissos, tarefas ou chaves reais. Nada de rastreadores, cookies ou formulários.

## Pronto quando

- Funcionar em 375, 768 e 1280 px, sem rolagem lateral e sem erros no console. Confira com capturas de tela.
- Funcionar por teclado, com foco visível, contraste AA e `prefers-reduced-motion` respeitado.
- As animações pararem quando estiverem fora da tela.
- Os links entre a página inicial e a política funcionarem.

Mostre o resultado local primeiro. Não crie repositório público, não publique e não faça push sem a minha aprovação. Depois de publicado, me diga os dois endereços para eu colocar na página de Branding do Google.
