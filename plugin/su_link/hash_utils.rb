module SketchupLink
  # Shared helpers for normalizing Hash keys to Symbols before parsing.
  module HashUtils
    module_function

    # Returns a shallow copy of +hash+ with all convertible keys converted to Symbols.
    def symbolize_keys(hash)
      raise ArgumentError, "Expected a Hash, got #{hash.class}." unless hash.is_a?(Hash)

      hash.transform_keys { |key| key.respond_to?(:to_sym) ? key.to_sym : key }
    end

    # Recursively converts Hash keys to Symbols across nested Hashes and Arrays.
    def deep_symbolize_keys(value)
      case value
      when Hash
        value.each_with_object({}) do |(key, val), result|
          sym_key = key.respond_to?(:to_sym) ? key.to_sym : key
          result[sym_key] = deep_symbolize_keys(val)
        end
      when Array
        value.map { |item| deep_symbolize_keys(item) }
      else
        value
      end
    end
  end
end
