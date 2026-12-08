import { createRequire } from 'node:module';

const require = createRequire(new URL('../web/package.json', import.meta.url));

export default {
  esbuild: { jsx: 'automatic' },
  resolve: {
    alias: {
      '@testing-library/react': require.resolve('@testing-library/react'),
      vitest: new URL('../web/node_modules/vitest/dist/index.js', import.meta.url).pathname,
      react: new URL('../web/node_modules/react', import.meta.url).pathname,
    },
  },
};
